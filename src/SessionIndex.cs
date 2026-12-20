namespace CodexMultiplet;

internal readonly record struct TerminalWindow(nint Handle, uint ProcessId);
internal readonly record struct SessionTarget(TerminalWindow Window, string SessionId, string? TabId = null);

internal sealed record TerminalSnapshot(TerminalWindow Window, Guid DesktopId, CodexTitle Title,
    int TabIndex = 0, string? TabId = null)
{
    public SessionTarget Target => new(Window, Title.Id, TabId);
}

internal sealed record SessionRow(SessionTarget Target, Guid DesktopId, int Number,
    string Name, SessionState State, bool Ambiguous = false, bool Unverified = false);

internal sealed class SessionIndex
{
    private readonly Dictionary<Guid, int> lastNumber = [];
    private Dictionary<(SessionTarget, int), SessionRow> previous = [];

    // Keep discovery order across scans, but only count visible neighbours on each desktop.
    public static IEnumerable<SessionRow> VisibleRows(IEnumerable<SessionRow> rows, bool verifiedOnly)
        => rows.Where(row => !verifiedOnly || !row.Unverified)
            .GroupBy(row => row.DesktopId)
            .SelectMany(group => group.OrderBy(row => row.Number)
                .Select((row, index) => row with { Number = index + 1 }));

    public IReadOnlyList<SessionRow> Update(IEnumerable<TerminalSnapshot> observations,
        IReadOnlySet<TerminalWindow>? unavailable = null,
        IReadOnlySet<(nint Window, CodexTitle Title)>? consoles = null)
    {
        var next = new Dictionary<(SessionTarget, int), SessionRow>();
        var rows = new List<SessionRow>();
        foreach (var group in observations.GroupBy(s => (s.Window, s.Title.Id)))
        {
            // Use the ordinal only to label duplicate captions, never to select a tab.
            bool duplicate = group.Count() > 1;
            var first = group.First();
            bool confirmed = !duplicate && consoles?.Contains((first.Window.Handle, first.Title)) == true;
            if (first.Title.ProjectOnly && duplicate)
                continue;
            bool ambiguous = duplicate && (group.Any(s => s.TabId == null) ||
                group.DistinctBy(s => s.TabId).Count() != group.Count());
            foreach (var tab in group)
            {
                var key = (tab.Target, ambiguous ? tab.TabIndex : 0);
                previous.TryGetValue(key, out var old);
                if (tab.Title.ProjectOnly && !confirmed)
                {
                    // An unambiguous observed tab can outlast a process probe.
                    // Hide its idle caption until the process is confirmed again,
                    // but retain its number for subsequent activity or prompts.
                    if (old is null)
                        continue;
                    if (tab.Title.State == SessionState.Ready)
                    {
                        next[key] = old;
                        continue;
                    }
                }
                int number = old?.Number ?? 0;
                if (old?.DesktopId != tab.DesktopId)
                {
                    number = lastNumber.GetValueOrDefault(tab.DesktopId) + 1;
                    lastNumber[tab.DesktopId] = number;
                }
                var title = tab.Title;
                bool unverified = !title.HasSessionId && title.State == SessionState.Ready &&
                    (ambiguous || old is not { Unverified: false, Ambiguous: false });
                string name = duplicate ? $"{title.Name} (tab {tab.TabIndex + 1})" : title.Name;
                var row = new SessionRow(tab.Target, tab.DesktopId, number, name, title.State, ambiguous, unverified);
                // The process can exit without restoring the title. Keep only
                // observed activity in history, and verify the process again next scan.
                rows.Add(confirmed && unverified ? row with { Unverified = false } : row);
                next[key] = row;
            }
        }

        // An inaccessible window supplies no evidence that a tab closed.
        if (unavailable is { Count: > 0 })
            foreach (var entry in previous)
                if (unavailable.Contains(entry.Value.Target.Window))
                    next.TryAdd(entry.Key, entry.Value);
        previous = next;
        return rows;
    }
}
