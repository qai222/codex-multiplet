namespace CodexMultiplet;

internal sealed class AttentionCycle
{
    private SessionTarget? lastTarget;

    // Rows are in desktop and session-number order. Use the target as the
    // anchor so changing status or numbering does not shift the cursor.
    public SessionRow? Next(SessionRow[] rows, bool backwards)
    {
        int anchor = Array.FindIndex(rows, row => row.Target == lastTarget);
        if (anchor < 0 && backwards)
            anchor = 0;

        for (int step = 1; step <= rows.Length; step++)
        {
            int position = backwards
                ? (anchor - step + rows.Length) % rows.Length
                : (anchor + step) % rows.Length;
            SessionRow row = rows[position];
            if (row.State == SessionState.NeedsInput && !row.Ambiguous)
            {
                lastTarget = row.Target;
                return row;
            }
        }

        return null;
    }
}
