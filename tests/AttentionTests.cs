using CodexMultiplet;

internal static class AttentionTests
{
    public static void Run()
    {
        var first = Sample(1, 1);
        var ready = Sample(2, 1) with { State = SessionState.Ready };
        var second = Sample(3, 2);
        var running = Sample(4, 2) with { State = SessionState.Running };
        var ambiguous = Sample(5, 3) with { Ambiguous = true };
        var third = Sample(6, 3);
        var unknown = Sample(7, 3) with { State = SessionState.Unknown };
        SessionRow[] rows = [first, ready, second, running, ambiguous, third, unknown];

        var cycle = new AttentionCycle();
        Equal(first, cycle.Next(rows, backwards: false));
        Equal(second, cycle.Next(rows, backwards: false));
        Equal(third, cycle.Next(rows, backwards: false));
        Equal(first, cycle.Next(rows, backwards: false));
        Equal(third, cycle.Next(rows, backwards: true));
        Equal(second, cycle.Next(rows, backwards: true));

        // Keep advancing from a session that has become ready or ambiguous.
        Equal(third, cycle.Next([first, second with { State = SessionState.Ready }, third], false));
        Equal(first, cycle.Next([first, second, third with { Ambiguous = true }], false));

        // A target survives changes to its name, number and desktop.
        var moved = first with { DesktopId = third.DesktopId, Number = 10, Name = "Renamed" };
        Equal(second, cycle.Next([second, third, moved], false));
        // Restart at either end if the previously selected target closes.
        Equal(third, cycle.Next([third, moved], false));
        Equal(moved, cycle.Next([moved], true));
        Equal(moved, cycle.Next([moved], true));
        Equal(null, cycle.Next([ready, running, ambiguous, unknown], false));
        Equal(null, cycle.Next([], true));

        var reverse = new AttentionCycle();
        Equal(third, reverse.Next(rows, backwards: true));
        Equal(second, reverse.Next(rows, backwards: true));
        Equal(first, reverse.Next(rows, backwards: true));
        Equal(third, reverse.Next(rows, backwards: true));
    }

    private static SessionRow Sample(int number, int desktop)
        => new(new SessionTarget(new TerminalWindow(number, 100), Id(number).ToString()),
            Id(desktop), number, $"Session {number}", SessionState.NeedsInput);

    private static Guid Id(int number) => new(number, 0, 0, new byte[8]);

    private static void Equal(SessionRow? expected, SessionRow? actual)
    {
        if (expected != actual)
            throw new InvalidOperationException($"Expected {expected}, got {actual}.");
    }
}
