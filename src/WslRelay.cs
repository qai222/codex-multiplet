using System.Diagnostics;
using System.Text;

namespace CodexMultiplet;

internal static class WslRelay
{
    public static Dictionary<DateTime, string> Discover(DateTime[] hosts)
    {
        if (hosts.Length == 0) return [];
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wsl.exe"), "--list --running --quiet")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.Unicode
        };
        using var process = Process.Start(info);
        if (process == null) return [];
        var output = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(1500))
        {
            process.Kill();
            throw new IOException("WSL listing timed out.");
        }
        if (process.ExitCode != 0) return [];

        var sockets = new List<(DateTime Time, string Path)>();
        foreach (string distro in output.GetAwaiter().GetResult().Split('\n', StringSplitOptions.TrimEntries))
        {
            if (distro.Length == 0 || distro is "." or ".." || distro.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                continue;
            var directory = new DirectoryInfo($@"\\wsl.localhost\{distro}\run\WSL");
            if (!directory.Exists) continue;
            foreach (var file in directory.EnumerateFiles("*_interop"))
                if (int.TryParse(file.Name.Split('_')[0], out int pid) && pid > 2)
                    sockets.Add((file.LastWriteTimeUtc, file.FullName));
        }
        return Match(hosts, sockets);
    }

    // WSL creates the Linux interop socket and Windows host together. There
    // is no shared PID. Require an isolated pair, never the nearest of several.
    internal static Dictionary<DateTime, string> Match(DateTime[] hosts, List<(DateTime Time, string Path)> sockets)
    {
        var matches = new Dictionary<DateTime, string>();
        foreach (var host in hosts)
        {
            if (hosts.Count(h => (host - h).Duration().TotalMilliseconds < 250) != 1) continue;
            var nearby = sockets.Where(s => (host - s.Time).Duration().TotalMilliseconds < 250).ToArray();
            if (nearby.Length == 1 && (host - nearby[0].Time).Duration().TotalMilliseconds <= 25)
                matches[host] = nearby[0].Path;
        }
        return matches;
    }

    public static bool CodexInForeground(string socket)
    {
        var root = Path.GetPathRoot(socket)!;
        var relay = Path.GetFileName(socket).Split('_')[0];
        var comm = File.ReadAllText(Path.Combine(root, "proc", relay, "comm")).Trim();
        if (!comm.StartsWith("Relay(", StringComparison.Ordinal) || !comm.EndsWith(')') ||
            !int.TryParse(comm.AsSpan(6, comm.Length - 7), out int child) || child <= 0)
            return false;

        string Stat(int pid) => File.ReadAllText(Path.Combine(root, "proc", pid.ToString(), "stat"));
        return Foreground(Stat(child), relay, Stat);
    }

    internal static bool Foreground(string child, string relay, Func<int, string> readStat)
    {
        // /proc/PID/stat fields after the parenthesized name start with
        // state, ppid, pgrp, session, tty_nr and tpgid (foreground group).
        int end = child.LastIndexOf(')');
        if (end < 0) return false;
        string[] fields = child[(end + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length < 6 || fields[1] != relay || fields[4] == "0" ||
            !int.TryParse(fields[5], out int group) || group <= 0) return false;
        string[] fg = readStat(group).Split(' ');
        return fg.Length >= 8 && fg[0] == fields[5] && fg[1] == "(codex)" &&
            fg[2] is "S" or "R" or "D" && fg[4] == fields[5] &&
            fg[5] == fields[3] && fg[6] == fields[4] && fg[7] == fields[5];
    }
}
