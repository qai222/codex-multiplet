namespace CodexMultiplet;

internal sealed class AttentionCycle
{
    private SessionTarget? lastTarget;

    // Rows are in desktop and session-number order. Use the target as the
    // anchor so changing status or numbering does not shift the cursor.
    public SessionRow? Next(IReadOnlyList<SessionRow> rows, bool backwards)
    {
        int anchor = backwards ? 0 : -1;
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Target == lastTarget)
            {
                anchor = i;
                break;
            }
        }

        for (int step = 1; step <= rows.Count; step++)
        {
            int position = backwards
                ? (anchor - step + rows.Count) % rows.Count
                : (anchor + step) % rows.Count;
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
