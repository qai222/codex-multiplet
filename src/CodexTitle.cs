using System.Globalization;

namespace CodexMultiplet;

internal enum SessionState { Ready, Running, NeedsInput, Unknown }

internal sealed record CodexTitle(string Id, string Name, SessionState State)
{
    private const string Separator = " | ";
    private const string Spinner = "⠋⠙⠹⠸⠼⠴⠦⠧⠇⠏";
    private const string CaptionPrefix = "caption:";
    public bool HasSessionId => !Id.StartsWith(CaptionPrefix, StringComparison.Ordinal);

    public static CodexTitle? Parse(string title)
    {
        // Codex optionally prepends a microphone indicator. Its approval title
        // replaces both the regular state and the spinner with a separate prefix.
        title = title.Trim();
        if (title.StartsWith("● ", StringComparison.Ordinal))
            title = title[2..];

        string[] fields = title.Split(Separator, 4, StringSplitOptions.None);
        if (fields.Length < 2)
            return null;

        bool needsInput = fields[0] is "[ ! ] Action Required" or "[ . ] Action Required";
        if (!string.Equals(fields[needsInput ? 1 : 0], "codex", StringComparison.OrdinalIgnoreCase))
            return ParseDefault(title, needsInput);

        // An active spinner uses spaces on both sides, so the state, spinner,
        // and session ID become one field. The idle and approval layouts use pipes.
        string stateText = fields[1].Split(' ', 2)[0];
        SessionState state = needsInput ? SessionState.NeedsInput : stateText switch
        {
            "Ready" => SessionState.Ready,
            "Starting" or "Working" or "Thinking" or "Waiting" => SessionState.Running,
            _ => SessionState.Unknown
        };
        int nameStart = 3;
        int lastSpace = fields[1].LastIndexOf(' ');
        string? id = lastSpace >= 0 && !needsInput ? ParseId(fields[1][(lastSpace + 1)..]) : null;
        if (id is not null)
            nameStart = 2;
        else if (fields.Length < 3 || (id = ParseId(fields[2])) is null)
        {
            // "Codex | review" can itself be a thread name. Reserve known
            // status fields for the ID format so a broken ID stays rejected.
            if (!needsInput && fields.Length >= 3 && state != SessionState.Unknown)
                return null;
            if (fields.Length >= 3 && Guid.TryParseExact(fields[2], "D", out _))
                return null;
            return ParseDefault(title, needsInput);
        }

        string name = string.Join(Separator, fields.Skip(nameStart)).Trim();
        return new CodexTitle(id, name.Length == 0 ? "Unnamed" : name, state);
    }

    private static CodexTitle? ParseDefault(string title, bool needsInput)
    {
        // CLI 0.179 defaults to "[spinner] thread name | project". A bare
        // project is indistinguishable from a shell. Preserve pipes in names.
        if (needsInput)
            title = title[(title.IndexOf(Separator, StringComparison.Ordinal) + Separator.Length)..];
        int end = title.LastIndexOf(Separator, StringComparison.Ordinal);
        if (end < 1)
            return null;

        string name = title[..end];
        string directory = title[(end + Separator.Length)..];
        bool running = name.Length >= 2 && Spinner.Contains(name[0]) && name[1] == ' ';
        if (running)
            name = name[2..];

        // Codex truncates by grapheme cluster, not by UTF-16 code unit.
        if (name.Length == 0 || name.Trim() != name || new StringInfo(name).LengthInTextElements > 48 ||
            directory.Length == 0 || directory.Trim() != directory || new StringInfo(directory).LengthInTextElements > 24 ||
            directory.IndexOfAny(['/', '\\', ':', '|']) >= 0)
            return null;

        // Keep the directory in the click guard, but ignore spinner and state changes.
        var state = needsInput ? SessionState.NeedsInput : running ? SessionState.Running : SessionState.Ready;
        return new CodexTitle(CaptionPrefix + name + Separator + directory, name, state);
    }

    private static string? ParseId(string value)
    {
        if (Guid.TryParseExact(value, "D", out Guid id) && id != Guid.Empty)
            return id.ToString("D");

        // Codex 0.177.4 limits the title field to 32 characters, replacing
        // the last seven UUID digits with three periods. Keep the observed key.
        if (value.Length == 32 && value.EndsWith("...", StringComparison.Ordinal) &&
            Guid.TryParseExact(value[..29] + "0000000", "D", out id) && id != Guid.Empty)
            return value.ToLowerInvariant();

        return null;
    }
}
