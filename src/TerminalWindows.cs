using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace CodexMultiplet;

internal sealed class TerminalWindows(WindowsDesktop desktops)
{
    public (List<TerminalSnapshot> Tabs, HashSet<TerminalWindow> Unavailable) Scan()
    {
        var unavailable = new HashSet<TerminalWindow>();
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
                    snapshots.Add(new TerminalSnapshot(window, desktopId, title, tab.Index, tab.RuntimeId));
            }
        }
        return (snapshots, unavailable);
    }

    public Guid Locate(SessionTarget target, bool needsInput)
    {
        using var tabs = ReadTabs(target.Window, out Guid desktop);
        var tab = Find(tabs, target);
        return tab != null && (!needsInput || tab.Title?.State == SessionState.NeedsInput)
            ? desktop : Guid.Empty;
    }

    public bool Select(SessionTarget target, Guid desktop, bool needsInput, CancellationToken token)
    {
        using (var tabs = ReadTabs(target.Window, out Guid current))
        {
            var tab = Find(tabs, target);
            if (tabs == null || tab == null || current != desktop || token.IsCancellationRequested ||
                (needsInput && tab.Title?.State != SessionState.NeedsInput))
                return false;
            if (IsSelected(tabs, tab))
                return true;
            if (!tab.TrySelect(target, desktop, needsInput, token))
                return false;
        }

        // The accessibility action may finish asynchronously.
        for (int attempt = 0; attempt < 12 && !token.IsCancellationRequested; attempt++)
        {
            using var tabs = ReadTabs(target.Window, out Guid current);
            var tab = Find(tabs, target);
            if (tabs != null)
            {
                if (tab == null || current != desktop)
                    return false;
                if (IsSelected(tabs, tab))
                    return true;
            }
            Thread.Sleep(50);
        }
        return false;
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
        try
        {
            desktopId = desktops.DesktopOf(window.Handle);
            if (desktopId == Guid.Empty)
                return null;
            tabs = TerminalTabs.Open(window.Handle);
            if (tabs != null && IsCurrentWindow(window) && desktopId == desktops.DesktopOf(window.Handle))
                return tabs;
        }
        catch (Exception error) when (TerminalTabs.AccessibilityError(error)) { }
        tabs?.Dispose();
        return null;
    }

    private static TerminalTabs.Tab? Find(TerminalTabs? tabs, SessionTarget target)
    {
        if (tabs == null) return null;
        var matches = tabs.Tabs.Where(tab => tab.Title?.Id == target.SessionId);
        if (target.TabId != null)
            matches = matches.Where(tab => tab.RuntimeId == target.TabId);
        return matches.Take(2).ToArray() is [var match] ? match : null;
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
