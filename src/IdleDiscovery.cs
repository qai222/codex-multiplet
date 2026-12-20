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
    private Task? pending, pendingWsl;
    private DateTime[] hosts = [];
    private Dictionary<DateTime, string> relays = [];
    private long nextDiscovery;

    public async Task<HashSet<(nint Window, CodexTitle Title)>> FindAsync(List<TerminalSnapshot> tabs)
    {
        if (pending is { IsCompleted: false } ||
            !tabs.Any(t => t.Title.ProjectOnly || !t.Title.HasSessionId && t.Title.State == SessionState.Ready))
            return [];

        // Leave the last 200 ms for console reads and returning native matches.
        long wslDeadline = Environment.TickCount64 + 600;
        var probe = Task.Run(() => ReadConsolesAsync(wslDeadline));
        pending = probe;
        try { return await probe.WaitAsync(TimeSpan.FromMilliseconds(800)); }
        catch (Exception e) when (Unavailable(e)) { return []; }
    }

    // Enumerate once. Only this task attaches to consoles, since the Windows
    // console association belongs to the entire process.
    private async Task<HashSet<(nint, CodexTitle)>> ReadConsolesAsync(long wslDeadline)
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

        long remaining = wslDeadline - Environment.TickCount64;
        if (clients.Count > 0 && remaining > 0)
        {
            var pids = await WslClientsAsync(() => ForegroundClients(clients), TimeSpan.FromMilliseconds(remaining));
            foreach (int pid in pids) ReadConsole(pid, matches);
        }
        return matches;
    }

    // A slow WSL share must not suppress native results or pile up tasks.
    // A late result is discarded, even if it completes before the next scan.
    internal async Task<int[]> WslClientsAsync(Func<int[]> read, TimeSpan timeout)
    {
        if (pendingWsl is { IsCompleted: false }) return [];
        var probe = Task.Run(read);
        pendingWsl = probe;
        try { return await probe.WaitAsync(timeout); }
        catch (Exception e) when (Unavailable(e)) { return []; }
    }

    private int[] ForegroundClients(Dictionary<DateTime, int> clients)
    {
        var pids = new List<int>();
        var times = clients.Keys.Order().ToArray();
        foreach (var (started, relay) in ResolveRelays(times, Environment.TickCount64, WslRelay.Discover))
        {
            try
            {
                if (clients[started] <= 0) continue;
                using var client = Process.GetProcessById(clients[started]);
                if (client.ProcessName.Equals("wsl", StringComparison.OrdinalIgnoreCase) &&
                    client.StartTime.ToUniversalTime() <= started && WslRelay.CodexInForeground(relay))
                    pids.Add(client.Id);
            }
            catch (Exception e) when (Unavailable(e)) { }
        }
        return pids.ToArray();
    }

    internal Dictionary<DateTime, string> ResolveRelays(DateTime[] times, long now,
        Func<DateTime[], Dictionary<DateTime, string>> discover)
    {
        // Resolve changed hosts immediately, and retry periodically since a running
        // distro or its interop sockets can be temporarily inaccessible.
        if (hosts.SequenceEqual(times) && now < nextDiscovery) return relays;
        hosts = times;
        nextDiscovery = now + 30_000;
        try { relays = discover(times); }
        catch (Exception e) when (Unavailable(e)) { relays = []; }
        return relays;
    }

    private static bool Unavailable(Exception e) => e is IOException or UnauthorizedAccessException
        or InvalidOperationException or ArgumentException or Win32Exception or NotSupportedException or TimeoutException;

    private static void ReadConsole(int pid, HashSet<(nint, CodexTitle)> matches)
    {
        var text = new StringBuilder(1024);
        nint owner;
        if (!AttachConsole(pid)) return;
        try
        {
            owner = GetWindow(GetConsoleWindow(), 4); // GW_OWNER is the Terminal window
            if (owner == 0 || GetConsoleTitle(text, text.Capacity) == 0) return;
        }
        finally { FreeConsole(); }

        if (CodexTitle.Parse(text.ToString()) is { HasSessionId: false } title)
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
