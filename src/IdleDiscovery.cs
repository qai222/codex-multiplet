using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CodexMultiplet;

// Process evidence is valid for this scan only. Never feed it back into
// SessionIndex's history of observed Codex activity.
internal sealed class IdleDiscovery
{
    private Task? pending;
    private DateTime[] hosts = [];
    private Dictionary<DateTime, string> relays = [];

    public async Task<HashSet<(nint Window, CodexTitle Title)>> FindAsync(List<TerminalSnapshot> tabs)
    {
        if (pending is { IsCompleted: false } ||
            !tabs.Any(t => t.Title.ProjectOnly || !t.Title.HasSessionId && t.Title.State == SessionState.Ready))
            return [];

        // An unresponsive WSL file share must not block title tracking or navigation.
        var probe = Task.Run(ReadConsoles);
        pending = probe;
        try { return await probe.WaitAsync(TimeSpan.FromMilliseconds(800)); }
        catch (Exception e) when (e is TimeoutException || Unavailable(e)) { return []; }
    }

    private HashSet<(nint, CodexTitle)> ReadConsoles()
    {
        var matches = new HashSet<(nint, CodexTitle)>();
        var clients = new Dictionary<DateTime, int>();
        foreach (var (name, pid, parent) in Processes())
        {
            try
            {
                if (name.Equals("codex.exe", StringComparison.OrdinalIgnoreCase))
                    ReadConsole(pid, matches);
                else if (name.Equals("wslhost.exe", StringComparison.OrdinalIgnoreCase))
                {
                    using var host = Process.GetProcessById(pid);
                    var time = host.StartTime.ToUniversalTime();
                    if (!clients.TryAdd(time, parent)) clients[time] = 0;
                }
            }
            catch (Exception e) when (Unavailable(e)) { }
        }

        // Every new WSL relay creates a new host. Resolve the Linux paths
        // only when that set changes, then recheck the foreground group live.
        var times = clients.Keys.Order().ToArray();
        if (!hosts.SequenceEqual(times))
        {
            try
            {
                relays = WslRelay.Discover(times);
                hosts = times;
            }
            catch (Exception e) when (Unavailable(e)) { return matches; }
        }
        foreach (var (started, relay) in relays)
        {
            try
            {
                if (clients[started] <= 0) continue;
                using var client = Process.GetProcessById(clients[started]);
                if (client.ProcessName.Equals("wsl", StringComparison.OrdinalIgnoreCase) &&
                    client.StartTime.ToUniversalTime() <= started && WslRelay.CodexInForeground(relay))
                    ReadConsole(client.Id, matches);
            }
            catch (Exception e) when (Unavailable(e)) { }
        }
        return matches;
    }

    private static bool Unavailable(Exception e) => e is IOException or UnauthorizedAccessException
        or InvalidOperationException or ArgumentException or Win32Exception or NotSupportedException;

    private static void ReadConsole(int pid, HashSet<(nint, CodexTitle)> matches)
    {
        if (!AttachConsole(pid)) return;
        var text = new StringBuilder(1024);
        nint owner;
        try
        {
            owner = GetWindow(GetConsoleWindow(), 4); // GW_OWNER is the Terminal window
            if (owner == 0 || GetConsoleTitle(text, text.Capacity) == 0) return;
        }
        finally { FreeConsole(); }

        if (CodexTitle.ParseTab(text.ToString()) is { HasSessionId: false } title)
            matches.Add((owner, title));
    }

    private static IEnumerable<(string Name, int Pid, int Parent)> Processes()
    {
        using var snapshot = CreateToolhelp32Snapshot(2, 0); // TH32CS_SNAPPROCESS
        var entry = new ProcessEntry { Size = Marshal.SizeOf<ProcessEntry>() };
        if (snapshot.IsInvalid || !Process32FirstW(snapshot, ref entry)) yield break;
        do { yield return (entry.Name, entry.Pid, entry.Parent); }
        while (Process32NextW(snapshot, ref entry));
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public int Size, Usage, Pid;
        public nuint Heap;
        public int Module, Threads, Parent, Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
    }

    [DllImport("kernel32.dll")] private static extern SafeFileHandle CreateToolhelp32Snapshot(int flags, int pid);
    [DllImport("kernel32.dll")] private static extern bool Process32FirstW(SafeFileHandle snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll")] private static extern bool Process32NextW(SafeFileHandle snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll")] private static extern bool AttachConsole(int pid);
    [DllImport("kernel32.dll")] private static extern bool FreeConsole();
    [DllImport("kernel32.dll")] private static extern nint GetConsoleWindow();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern uint GetConsoleTitle(StringBuilder text, int length);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, int command);
}
