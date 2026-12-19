using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace CodexMultiplet;

internal sealed class TerminalWindows(WindowsDesktop desktops)
{
    public IReadOnlySet<TerminalWindow> Unavailable { get; private set; } = new HashSet<TerminalWindow>();

    public IReadOnlyList<TerminalSnapshot> Scan()
    {
        var unavailable = new HashSet<TerminalWindow>();
        Unavailable = unavailable;
        var windows = new List<TerminalWindow>();
        var processes = new HashSet<uint>();
        foreach (Process process in Process.GetProcessesByName("WindowsTerminal"))
        {
            using (process)
                processes.Add((uint)process.Id);
        }

        EnumWindows((handle, _) =>
        {
            GetWindowThreadProcessId(handle, out uint processId);
            if (processes.Contains(processId) && IsTerminalWindow(handle))
                windows.Add(new TerminalWindow(handle, processId));
            return true;
        }, nint.Zero);

        var snapshots = new List<TerminalSnapshot>();
        foreach (TerminalWindow window in windows)
        {
            using TerminalTabs? tabs = ReadTabs(window, out Guid desktopId);
            if (tabs is null)
            {
                unavailable.Add(window);
                continue;
            }

            foreach (TerminalTabs.Tab tab in tabs.Tabs)
            {
                if (tab.Title is { } title)
                    snapshots.Add(new TerminalSnapshot(window, desktopId, title, tab.Index));
            }
        }
        return snapshots;
    }

    public TerminalSnapshot? Read(SessionTarget target)
    {
        using TerminalTabs? tabs = ReadTabs(target.Window, out Guid desktopId);
        TerminalTabs.Tab? tab = FindUnique(tabs, target);
        return tab?.Title is { } title ? new TerminalSnapshot(target.Window, desktopId, title, tab.Index) : null;
    }

    public bool Select(SessionTarget target, Guid desktopId, bool needsInput, CancellationToken token)
    {
        // The provider exposes a default Switch action. Some implementations
        // support accSelect instead, so try that with a fresh tree if needed.
        foreach (bool defaultAction in new[] { true, false })
        {
            if (token.IsCancellationRequested)
                return false;

            using (TerminalTabs? tabs = ReadTabs(target.Window, out Guid currentDesktop))
            {
                TerminalTabs.Tab? tab = FindUnique(tabs, target);
                if (token.IsCancellationRequested || tabs is null || tab is null || desktopId != currentDesktop ||
                    (needsInput && tab.Title?.State != SessionState.NeedsInput))
                    return false;

                if (IsSelected(tabs, tab))
                    return !token.IsCancellationRequested;

                if (!MatchesDesktop(target.Window, desktopId) || token.IsCancellationRequested)
                    return false;
                if (!tab.TrySelect(target, needsInput, defaultAction, token))
                    continue;
            }

            // The action is asynchronous. Verify using current accessibility
            // state and identity rather than trusting the action's HRESULT.
            for (int attempt = 0; attempt < 12; attempt++)
            {
                if (token.IsCancellationRequested)
                    return false;
                if (IsSelected(target, desktopId))
                    return !token.IsCancellationRequested;
                Thread.Sleep(50);
            }
        }
        return false;
    }

    public bool IsSelected(SessionTarget target, Guid desktopId)
    {
        using TerminalTabs? tabs = ReadTabs(target.Window, out Guid currentDesktop);
        TerminalTabs.Tab? tab = FindUnique(tabs, target);
        return desktopId == currentDesktop && tabs is not null && tab is not null && IsSelected(tabs, tab);
    }

    public static bool Focus(TerminalWindow window)
    {
        if (!IsCurrentWindow(window))
            return false;

        nint handle = window.Handle;
        if (IsIconic(handle))
            ShowWindowAsync(handle, 9); // SW_RESTORE

        if (GetForegroundWindow() != handle)
            SetForegroundWindow(handle);
        return IsFocused(window);
    }

    public static bool IsFocused(TerminalWindow window) =>
        IsCurrentWindow(window) && !IsIconic(window.Handle) && GetForegroundWindow() == window.Handle;

    private TerminalTabs? ReadTabs(TerminalWindow window, out Guid desktopId)
    {
        desktopId = Guid.Empty;
        if (!IsCurrentWindow(window))
            return null;

        TerminalTabs? tabs = null;
        bool success = false;
        try
        {
            desktopId = desktops.DesktopOf(window.Handle);
            if (desktopId == Guid.Empty)
                return null;
            tabs = TerminalTabs.Open(window.Handle);
            if (tabs is null || !MatchesDesktop(window, desktopId))
                return null;

            success = true;
            return tabs;
        }
        catch (Exception error) when (error is COMException or InvalidComObjectException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
        finally
        {
            if (!success)
                tabs?.Dispose();
        }
    }

    private bool MatchesDesktop(TerminalWindow window, Guid desktopId)
    {
        try
        {
            return desktopId != Guid.Empty && IsCurrentWindow(window) && desktops.DesktopOf(window.Handle) == desktopId;
        }
        catch (Exception error) when (error is COMException or InvalidComObjectException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private static TerminalTabs.Tab? FindUnique(TerminalTabs? tabs, SessionTarget target)
    {
        TerminalTabs.Tab[]? matches = tabs?.Tabs.Where(tab => tab.Title?.Id == target.SessionId).Take(2).ToArray();
        return matches is { Length: 1 } ? matches[0] : null;
    }

    private static bool IsSelected(TerminalTabs tabs, TerminalTabs.Tab tab)
        => tab.IsSelected && tabs.Tabs.Count(item => item.IsSelected) == 1;

    private static bool IsCurrentWindow(TerminalWindow window)
    {
        GetWindowThreadProcessId(window.Handle, out uint processId);
        return processId == window.ProcessId && IsTerminalWindow(window.Handle);
    }

    private static bool IsTerminalWindow(nint window)
    {
        if (!IsWindowVisible(window))
            return false;
        var name = new StringBuilder(256);
        return GetClassName(window, name, name.Capacity) != 0 && name.ToString() == "CASCADIA_HOSTING_WINDOW_CLASS";
    }

    private delegate bool EnumWindowCallback(nint window, nint state);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowCallback callback, nint state);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int length);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
}
