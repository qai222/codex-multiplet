namespace CodexMultiplet;

internal readonly record struct TerminalWindow(nint Handle, uint ProcessId);
internal readonly record struct SessionTarget(TerminalWindow Window, string SessionId);

internal sealed record TerminalSnapshot(TerminalWindow Window, Guid DesktopId, CodexTitle Title, int TabIndex = 0)
{
    public SessionTarget Target => new(Window, Title.Id);
}

internal sealed record SessionRow(SessionTarget Target, Guid DesktopId, int Number,
    string Name, SessionState State, bool Ambiguous = false, bool Unverified = false);

internal sealed record SessionView(IReadOnlyList<SessionRow> Rows, int HiddenTitles);

internal sealed class SessionIndex
{
    // The ordinal is used only to distinguish copies for display. Never use a
    // cached tab position to activate a session after a reorder or close.
    private readonly record struct Slot(SessionTarget Target, int Copy);
    private Dictionary<Slot, (Guid DesktopId, int Number)> numbers = [];
    // A transient accessibility failure should not renumber every tab on recovery.
    private Dictionary<Slot, (Guid DesktopId, int Number)> priorNumbers = [];
    private readonly Dictionary<Guid, int> lastNumber = [];
    private HashSet<SessionTarget> activeCaptions = [];

    public SessionView Update(IEnumerable<TerminalSnapshot> observations, bool includeUnverified = false,
        IReadOnlySet<TerminalWindow>? unavailable = null)
    {
        var snapshots = observations.DistinctBy(s => (s.Window, s.TabIndex)).ToArray();
        var nextNumbers = new Dictionary<Slot, (Guid DesktopId, int Number)>();
        var nextCaptions = new HashSet<SessionTarget>();
        var rows = new List<SessionRow>(snapshots.Length);
        int hidden = 0;
        foreach (var group in snapshots.GroupBy(s => s.Target))
        {
            bool ambiguous = group.Count() > 1;
            int copy = 0;
            foreach (var snapshot in group)
            {
                var title = snapshot.Title;
                // An arbitrary idle "name | folder" is weak evidence. Require
                // a Codex activity signal in the same window on this or a
                // preceding continuous scan, unless the user opts in.
                bool unverified = !title.HasSessionId && title.State == SessionState.Ready &&
                    (ambiguous || !activeCaptions.Contains(snapshot.Target));
                if (unverified && !includeUnverified)
                {
                    hidden++;
                    continue;
                }
                if (!title.HasSessionId && !unverified && !ambiguous)
                    nextCaptions.Add(snapshot.Target);

                var slot = new Slot(snapshot.Target, copy++);
                if ((!numbers.TryGetValue(slot, out var previous) &&
                    !priorNumbers.TryGetValue(slot, out previous)) || previous.DesktopId != snapshot.DesktopId)
                {
                    int number = lastNumber.GetValueOrDefault(snapshot.DesktopId) + 1;
                    lastNumber[snapshot.DesktopId] = number;
                    previous = (snapshot.DesktopId, number);
                }
                nextNumbers[slot] = previous;
                rows.Add(new SessionRow(snapshot.Target, snapshot.DesktopId, previous.Number,
                    title.Name, title.State, ambiguous, unverified));
            }
        }
        // An inaccessible tab strip supplies no evidence of a tab closing.
        // Preserve verified names only while the same HWND and PID still exist.
        if (unavailable is { Count: > 0 })
        {
            nextCaptions.UnionWith(activeCaptions.Where(t => unavailable.Contains(t.Window)));
            foreach (var entry in numbers)
                if (unavailable.Contains(entry.Key.Target.Window))
                    nextNumbers.TryAdd(entry.Key, entry.Value);
        }
        activeCaptions = nextCaptions;
        priorNumbers = numbers;
        numbers = nextNumbers;
        return new SessionView(rows, hidden);
    }

    public static bool Matches(SessionTarget target, TerminalSnapshot? current) => current?.Target == target;
}
