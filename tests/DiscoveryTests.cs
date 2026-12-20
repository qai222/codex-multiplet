using CodexMultiplet;

internal static class DiscoveryTests
{
    public static void Run()
    {
        NodeForeground();
        RelayRecovery();
        BlockedWsl().GetAwaiter().GetResult();
    }

    private static void NodeForeground()
    {
        const string shell = "92 (my shell) S 91 92 92 34821 101";
        const string node = "101 (node) S 92 101 92 34821 101";
        const string codex = "102 (codex) R 101 101 92 34821 101";
        bool Check(string process, string leader = node) => WslRelay.Foreground(shell, "91",
            pid => pid == 101 ? leader : pid == 102 ? process : throw new IOException(),
            pid => pid == 101 ? "103 102\n" : throw new InvalidOperationException("Unexpected children read"));

        Require(Check(codex), "Foreground Node-led Codex missing");
        foreach (var invalid in new[] { "103 (codex) R 101 101 92 34821 101",
            codex.Replace(" R ", " Z "), codex.Replace(" R ", " T "),
            codex.Replace("R 101", "R 92"), codex.Replace("101 101", "101 102"),
            codex.Replace("92 34821", "93 34821"), codex.Replace("34821", "34822"),
            codex.Replace("34821 101", "34821 102"), codex.Replace("codex", "bash") })
            Require(!Check(invalid), $"Invalid foreground child accepted ({invalid})");
        Require(!Check(codex, node.Replace("node", "bash")), "Unrelated leader accepted");
        Require(!Check(codex, node.Replace(" S ", " Z ")), "Zombie Node leader accepted");
        Require(!WslRelay.Foreground(shell, "91", _ => node, _ => ""), "Node without children accepted");
    }

    private static void RelayRecovery()
    {
        var discovery = new IdleDiscovery();
        var host = new DateTime(2026, 1, 1);
        int attempts = 0;
        Dictionary<DateTime, string> Discover(DateTime[] _)
        {
            attempts++;
            if (attempts == 1) throw new IOException("Unavailable distro");
            if (attempts == 2) return [];
            return new() { [host] = "relay" };
        }
        Require(discovery.ResolveRelays([host], 0, Discover).Count == 0, "Missing initial relay expected");
        Require(discovery.ResolveRelays([host], 1000, Discover).Count == 0 && attempts == 1, "Failure was not throttled");
        Require(discovery.ResolveRelays([host], 30000, Discover).Count == 0 && attempts == 2, "Empty listing expected");
        Require(discovery.ResolveRelays([host], 31000, Discover).Count == 0 && attempts == 2, "Empty listing was not throttled");
        Require(discovery.ResolveRelays([host], 60000, Discover).GetValueOrDefault(host) == "relay" && attempts == 3,
            "Relay did not recover with unchanged hosts");
    }

    private static async Task BlockedWsl()
    {
        var discovery = new IdleDiscovery();
        using var release = new ManualResetEventSlim();
        int attempts = 0;
        int[] ReadWsl()
        {
            if (Interlocked.Increment(ref attempts) != 1) return [3];
            release.Wait();
            return [2];
        }
        var timeout = TimeSpan.FromMilliseconds(150);
        try
        {
            Require((await discovery.WslClientsAsync(ReadWsl, timeout)).Length == 0,
                "Blocked WSL should time out");
            Require((await discovery.WslClientsAsync(ReadWsl, timeout)).Length == 0,
                "Stale WSL results during timeout");
            Require(Volatile.Read(ref attempts) == 1, "WSL probe overlapped a blocked probe");
        }
        finally { release.Set(); }

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            var result = await discovery.WslClientsAsync(ReadWsl, timeout);
            Require(!result.Contains(2), "Late WSL evidence reused in a later scan");
            if (result is [3]) return;
            await Task.Delay(10);
        }
        throw new InvalidOperationException("WSL probe did not recover");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
