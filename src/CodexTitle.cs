using System.Globalization;

namespace CodexMultiplet;

internal enum SessionState { Ready, Running, NeedsInput, Unknown }

internal sealed record CodexTitle(string Id, string Name, SessionState State)
{
    private const string Separator = " | ";
    private const string Spinner = "⠋⠙⠹⠸⠼⠴⠦⠧⠇⠏";
    private const string CaptionPrefix = "caption:";
    public bool HasSessionId => !Id.StartsWith(CaptionPrefix, StringComparison.Ordinal);

    public bool ProjectOnly => !HasSessionId && !Id.Contains(Separator, StringComparison.Ordinal);

    // The tab strip may supply a bare project. SessionIndex requires fresh
    // process evidence for this case, since any shell can have the same title.
    public static CodexTitle? ParseTab(string title) => Parse(title, allowProject: true);

    public static CodexTitle? Parse(string title, bool allowProject = false)
    {
        // Codex optionally prepends a microphone indicator. Its approval title
        // replaces both the regular state and the spinner with a separate prefix.
        title = title.Trim();
        if (title.StartsWith("● ", StringComparison.Ordinal))
            title = title[2..];

        string[] fields = title.Split(Separator);
        if (fields.Length < 2)
            return allowProject ? ParseDefault(title, false, true) : null;

        bool needsInput = fields[0] is "[ ! ] Action Required" or "[ . ] Action Required";
        // Name-first titles end in "codex | status | id". Action prompts
        // omit the status. Work from the end because names can contain pipes.
        int start = needsInput ? 1 : 0;
        int marker = fields.Length - (needsInput ? 2 : 3);
        if (HasSpinner(fields[start]))
            fields[start] = fields[start][2..];
        if (marker >= start && fields[marker].Equals("codex", StringComparison.OrdinalIgnoreCase))
        {
            var explicitState = needsInput ? SessionState.NeedsInput : ParseState(fields[^2]);
            if (ParseId(fields[^1]) is { } sessionId)
            {
                string thread = marker == start ? "Unnamed" : string.Join(Separator, fields[start..marker]);
                return new CodexTitle(sessionId, thread, explicitState);
            }
            if (!needsInput && explicitState != SessionState.Unknown)
                return null;
        }

        if (!fields[start].Equals("codex", StringComparison.OrdinalIgnoreCase))
            return ParseDefault(title, needsInput, allowProject);

        // Original app-first format. An active spinner uses spaces on both
        // sides, so the state, spinner and session ID become one field.
        var state = needsInput ? SessionState.NeedsInput : ParseState(fields[1].Split(' ', 2)[0]);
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
            return ParseDefault(title, needsInput, allowProject);
        }

        string name = string.Join(Separator, fields.Skip(nameStart)).Trim();
        return new CodexTitle(id, name.Length == 0 ? "Unnamed" : name, state);
    }

    private static SessionState ParseState(string value) => value switch
    {
        "Ready" => SessionState.Ready,
        "Starting" or "Working" or "Thinking" or "Waiting" => SessionState.Running,
        _ => SessionState.Unknown
    };

    private static bool HasSpinner(string text) =>
        text.Length >= 2 && Spinner.Contains(text[0]) && text[1] == ' ';

    private static CodexTitle? ParseDefault(string title, bool needsInput, bool allowProject)
    {
        // CLI 0.179 defaults to "[spinner] [thread name | ]project".
        if (needsInput)
            title = title[(title.IndexOf(Separator, StringComparison.Ordinal) + Separator.Length)..];
        bool running = HasSpinner(title);
        if (running) title = title[2..];
        int end = title.LastIndexOf(Separator, StringComparison.Ordinal);
        if (end < 0 && !allowProject) return null;
        string directory = end < 0 ? title : title[(end + Separator.Length)..];
        string name = end < 0 ? directory : title[..end];
        if (!ValidProject(directory) || name.Length == 0 || name.Trim() != name ||
            new StringInfo(name).LengthInTextElements > 48)
            return null;

        // Keep the directory in the click guard, but ignore spinner and state changes.
        var state = needsInput ? SessionState.NeedsInput : running ? SessionState.Running : SessionState.Ready;
        return new CodexTitle(CaptionPrefix + title, name, state);
    }

    private static bool ValidProject(string directory) =>
        directory.Length != 0 && directory.Trim() == directory && new StringInfo(directory).LengthInTextElements <= 24 &&
        directory.IndexOfAny(['/', '\\', ':', '|']) < 0;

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
