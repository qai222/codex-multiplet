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
        foreach (string distro in output.WaitAsync(TimeSpan.FromMilliseconds(1500)).GetAwaiter().GetResult()
            .Split('\n', StringSplitOptions.TrimEntries))
        {
            if (distro.Length == 0 || distro is "." or ".." || distro.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                continue;
            try
            {
                var directory = new DirectoryInfo($@"\\wsl.localhost\{distro}\run\WSL");
                if (!directory.Exists) continue;
                var found = directory.EnumerateFiles("*_interop")
                    .Where(file => int.TryParse(file.Name.Split('_')[0], out int pid) && pid > 2)
                    .Select(file => (file.LastWriteTimeUtc, file.FullName)).ToArray();
                sockets.AddRange(found);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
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
        string Children(int pid) => File.ReadAllText(Path.Combine(root, "proc", pid.ToString(), "task", pid.ToString(), "children"));
        return Foreground(Stat(child), relay, Stat, Children);
    }

    internal static bool Foreground(string child, string relay, Func<int, string> readStat, Func<int, string>? readChildren = null)
    {
        string[] shell = StatFields(child);
        if (shell.Length < 8 || shell[3] != relay || shell[6] == "0" ||
            !int.TryParse(shell[7], out int group) || group <= 0) return false;

        bool InForeground(string[] fields) => fields.Length >= 8 && fields[2] is "S" or "R" or "D" &&
            fields[4] == shell[7] && fields[5] == shell[5] && fields[6] == shell[6] && fields[7] == shell[7];

        string[] leader = StatFields(readStat(group));
        if (!InForeground(leader) || leader[0] != shell[7]) return false;
        if (leader[1] == "codex") return true;
        if (leader[1] != "node" || readChildren == null) return false;

        // The npm CLI runs Codex as a direct child of the foreground Node process.
        foreach (var entry in readChildren(group).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(entry, out int pid) || pid <= 0) continue;
            try
            {
                string[] process = StatFields(readStat(pid));
                if (InForeground(process) && process[0] == entry && process[1] == "codex" && process[3] == leader[0])
                    return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return false;
    }

    private static string[] StatFields(string stat)
    {
        // pid, parenthesized name, state, ppid, pgrp, session, tty_nr, tpgid
        int start = stat.IndexOf('('), end = stat.LastIndexOf(')');
        if (start <= 0 || end <= start) return [];
        return [stat[..start].Trim(), stat[(start + 1)..end],
            ..stat[(end + 1)..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];
    }
}
