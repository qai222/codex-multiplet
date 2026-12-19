using CodexMultiplet;

var tests = new (string Name, Action Check)[]
{
    ("Codex title formats", TitleFormats),
    ("Default Codex titles and state transitions", DefaultTitles),
    ("Default captions stay scoped to their windows", DefaultWindows),
    ("Ordinary and incomplete titles", IgnoreOtherTitles),
    ("One row per tab and duplicate names", OnePerTab),
    ("Stable numbering and automatic whole-window moves", DesktopMoves),
    ("Automatic tab reassociation after source window closes", TabMoves),
    ("Multiple windows showing the same thread", ResumedThreadTwice),
    ("Stale clicks", StaleLinks),
    ("Duplicate tabs cannot be targeted", DuplicateTabs),
    ("Unverified captions need evidence", CaptionEvidence),
    ("Interrupted scan and recovery", Recovery),
    ("Default title Unicode and delimiters", UnicodeTitles),
    ("Thread names with Codex prefix", CodexPrefix),
    ("Attention shortcuts", AttentionTests.Run)
};

int failures = 0;
foreach ((string name, Action check) in tests)
{
    try
    {
        check();
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception error)
    {
        Console.Error.WriteLine($"FAIL {name} — {error.Message}");
        failures++;
    }
}
return failures == 0 ? 0 : 1;

static void TitleFormats()
{
    string id = Id(1).ToString();
    Equal(new CodexTitle(id, "Backend dev", SessionState.Ready), CodexTitle.Parse($"codex | Ready | {id} | Backend dev"));
    Equal(new CodexTitle(id, "Unnamed", SessionState.Ready), CodexTitle.Parse($"codex | Ready | {id}"));
    Equal(new CodexTitle(id, "A | B | C", SessionState.Running), CodexTitle.Parse($"codex | Thinking ⠋ {id} | A | B | C"));
    const string abbreviated = "11111111-2222-4333-8444-55555...";
    Equal(new CodexTitle(abbreviated, "Unnamed", SessionState.Running), CodexTitle.Parse($"codex | Starting ? {abbreviated}"));
    Equal(new CodexTitle(abbreviated, "Tracker acceptance", SessionState.Running), CodexTitle.Parse($"codex | Working ⠙ {abbreviated} | Tracker acceptance"));
    Equal(new CodexTitle(abbreviated, "Backend", SessionState.Ready), CodexTitle.Parse($"codex | Ready | {abbreviated} | Backend"));
    Equal(new CodexTitle(abbreviated, "Backend", SessionState.NeedsInput), CodexTitle.Parse($"[ . ] Action Required | codex | {abbreviated} | Backend"));
    Equal(SessionState.Running, CodexTitle.Parse($"codex | Waiting | {id}")!.State);
    Equal(SessionState.Running, CodexTitle.Parse($"codex | Working ⠴ {id}")!.State);
    Equal(SessionState.Running, CodexTitle.Parse($"codex | Starting | {id}")!.State);
    Equal(SessionState.Unknown, CodexTitle.Parse($"codex | An unfamiliar state | {id}")!.State);
    Equal(SessionState.Ready, CodexTitle.Parse($"codex | Ready | {id} | Action Required")!.State);
    Equal(SessionState.NeedsInput, CodexTitle.Parse($"[ ! ] Action Required | codex | {id} | Name")!.State);
    Equal(SessionState.NeedsInput, CodexTitle.Parse($"● [ . ] Action Required | codex | {id}")!.State);
}

static void DefaultTitles()
{
    const string caption = "Build a sample chart | demo";
    var ready = CodexTitle.Parse(caption)!;
    Equal(false, ready.HasSessionId);
    Equal("Build a sample chart", ready.Name);
    Equal(SessionState.Ready, ready.State);
    foreach (char frame in "⠋⠙⠹⠸⠼⠴⠦⠧⠇⠏")
        Equal(ready with { State = SessionState.Running }, CodexTitle.Parse($"{frame} {caption}"));
    foreach (string prefix in new[] { "[ ! ]", "[ . ]" })
        Equal(ready with { State = SessionState.NeedsInput }, CodexTitle.Parse($"{prefix} Action Required | {caption}"));
    Equal("Compare sample results",
        CodexTitle.Parse("Compare sample results | example_long_folder_n...")!.Name);
    Equal(SessionState.Running, CodexTitle.Parse("● ⠸ Improve sample charts | another_sample_folder...")!.State);
}

static void DefaultWindows()
{
    const string caption = "Improve sample charts | example_long_folder_n...";
    var index = new SessionIndex();
    var first = Sample(1, 1, 1) with { Title = CodexTitle.Parse("⠇ " + caption)! };
    var second = Sample(2, 1, 2) with { Title = CodexTitle.Parse(caption)! };
    var idle = first with { Title = second.Title };
    var target = index.Update([first], false).Rows.Single().Target;
    Equal(true, SessionIndex.Matches(target, idle));
    Equal(false, SessionIndex.Matches(target, second));
    Equal(false, SessionIndex.Matches(target, first with { Title = CodexTitle.Parse("Improve sample charts | another")! }));
    Equal(false, SessionIndex.Matches(target, first with { Title = CodexTitle.Parse("Other | example_long_folder_n...")! }));
    var view = index.Update([idle, second], true);
    Equal(2, view.Rows.Count);
    Equal(1, view.Rows[0].Number);
    Equal(2, view.Rows[1].Number);
    Equal(2, index.Update([idle, second], true).Rows.Count);
}

static void IgnoreOtherTitles()
{
    Equal(null, CodexTitle.Parse("Ubuntu"));
    Equal(null, CodexTitle.Parse("Shell maintenance"));
    Equal(null, CodexTitle.Parse("user@host: ~/projects"));
    Equal(null, CodexTitle.Parse("⠸ demo"));
    Equal(null, CodexTitle.Parse("editor | /home/user"));
    Equal(null, CodexTitle.Parse("[ ! ] Action Required | notes"));
    Equal(null, CodexTitle.Parse($"notes | Ready | {Id(1)} | codex"));
    Equal(null, CodexTitle.Parse("codex | Ready | "));
    Equal(null, CodexTitle.Parse($"codex | Ready | {Guid.Empty}"));
    Equal(null, CodexTitle.Parse("codex | Ready | 11111111-2222-4333..."));
}

static void OnePerTab()
{
    var index = new SessionIndex();
    SessionView view = index.Update([Sample(1, 1, 1), Sample(1, 1, 2) with { TabIndex = 2 }, Sample(2, 1, 3)], false);
    Equal(3, view.Rows.Count);
    Equal("Same name", view.Rows[0].Name);
    Equal("Same name", view.Rows[1].Name);
    Equal(Id(1).ToString(), view.Rows[0].Target.SessionId);
    Equal(Id(3).ToString(), view.Rows[2].Target.SessionId);
    Equal(2, index.Update([Sample(1, 1, 2)], false).Rows.Single().Number);
    Equal(Id(2).ToString(), index.Update([Sample(1, 1, 2)], false).Rows.Single().Target.SessionId);
    Equal(0, index.Update([], false).Rows.Count);
}

static void DesktopMoves()
{
    var index = new SessionIndex();
    SessionView first = index.Update([Sample(1, 1, 1), Sample(2, 1, 2), Sample(3, 2, 3)], false);
    Equal(1, first.Rows[0].Number);
    Equal(2, first.Rows[1].Number);
    Equal(1, first.Rows[2].Number);
    TerminalSnapshot renamed = Sample(2, 1, 2) with { Title = new CodexTitle(Id(2).ToString(), "Renamed", SessionState.Running) };
    Equal(2, index.Update([renamed], false).Rows.Single().Number);
    SessionView moved = index.Update([Sample(3, 2, 3), Sample(2, 2, 2)], false);
    Equal((Id(2), 2), (moved.Rows[1].DesktopId, moved.Rows[1].Number));
    Equal(2, index.Update([Sample(2, 2, 2)], true).Rows.Single().Number);
}

static void TabMoves()
{
    var index = new SessionIndex();
    SessionRow original = index.Update([Sample(1, 1, 1)], false).Rows.Single();
    index.Update([], false);
    SessionView refreshed = index.Update([Sample(2, 1, 1)]);
    Equal(false, SessionIndex.Matches(original.Target, Sample(2, 1, 1)));
    Equal(Sample(2, 1, 1).Target, refreshed.Rows.Single().Target);
}

static void ResumedThreadTwice()
{
    var index = new SessionIndex();
    SessionView view = index.Update([Sample(1, 1, 1), Sample(2, 1, 1)], false);
    Equal(2, view.Rows.Count);
    Equal(false, view.Rows.Any(row => row.Ambiguous));
}

static void DuplicateTabs()
{
    var index = new SessionIndex();
    var a = Sample(1, 1, 1);
    var b = a with { TabIndex = 1 };
    var rows = index.Update([a, b]).Rows;
    Equal(2, rows.Count);
    Equal(true, rows.All(row => row.Ambiguous));
    Equal(false, rows[0].Number == rows[1].Number);
    Equal(false, index.Update([b]).Rows.Single().Ambiguous);
}

static void CaptionEvidence()
{
    var index = new SessionIndex();
    var idle = Sample(1, 1, 1) with { Title = CodexTitle.Parse("Editor | sample")! };
    var active = idle with { Title = CodexTitle.Parse("⠦ Editor | sample")! };
    Equal(1, index.Update([idle]).HiddenTitles);
    Equal(0, index.Update([idle]).Rows.Count);
    Equal(true, index.Update([idle], true).Rows.Single().Unverified);
    Equal(0, index.Update([idle]).Rows.Count);
    int n = index.Update([active]).Rows.Single().Number;
    Equal(n, index.Update([idle]).Rows.Single().Number);
    Equal(0, index.Update([idle with { Window = new(2, 100) }]).Rows.Count);
    Equal(0, index.Update([idle]).Rows.Count);
    Equal(true, index.Update([active, idle with { TabIndex = 3 }]).Rows.Single().Ambiguous);
}

static void Recovery()
{
    var index = new SessionIndex();
    var idle = Sample(2, 1, 1) with { Title = CodexTitle.Parse("Codex | sample")! };
    var active = idle with { Title = CodexTitle.Parse("⠦ Codex | sample")! };
    var approval = idle with { Title = CodexTitle.Parse("[ ! ] Action Required | Codex | sample")! };
    var first = index.Update([active]).Rows.Single();
    Equal(first.Number, index.Update([idle]).Rows.Single().Number);
    var inaccessible = new HashSet<TerminalWindow> { idle.Window };
    for (int i = 0; i < 4; i++)
        Equal(0, index.Update([], unavailable: inaccessible).Rows.Count);
    var recovered = index.Update([idle]).Rows.Single();
    Equal(first.Number, recovered.Number);
    Equal(false, recovered.Unverified);
    Equal(SessionState.NeedsInput, index.Update([approval]).Rows.Single().State);
    index.Update([]);
    Equal(0, index.Update([idle]).Rows.Count);
}

static void UnicodeTitles()
{
    string name = new string('a', 46) + "🧪🧪";
    string project = new string('b', 23) + "🧪";
    string caption = $"{name} | {project}";
    var active = CodexTitle.Parse($"⠴ {caption}")!;
    Equal(name, active.Name);
    Equal(SessionState.Running, active.State);
    Equal(active with { State = SessionState.NeedsInput }, CodexTitle.Parse($"[ ! ] Action Required | {caption}"));
    Equal(null, CodexTitle.Parse($"⠴ X{caption}"));
    Equal(null, CodexTitle.Parse($"⠴ {caption}X"));
    Equal("Review | draft | v2", CodexTitle.Parse("⠦ Review | draft | v2 | sample")!.Name);
    Equal(SessionState.NeedsInput, CodexTitle.Parse("[ . ] Action Required | A | B | Ready")!.State);
    Equal(null, CodexTitle.Parse("codex | Ready | invalid"));
    var idle = Sample(1, 1, 1) with { Title = CodexTitle.Parse("notes | Ready")! };
    Equal(0, new SessionIndex().Update([idle]).Rows.Count);
}

static void CodexPrefix()
{
    const string caption = "Codex | review | sample";
    var active = CodexTitle.Parse($"⠹ {caption}")!;
    Equal("Codex | review", active.Name);
    Equal(false, active.HasSessionId);
    Equal(SessionState.Running, active.State);
    var idle = CodexTitle.Parse(caption)!;
    Equal(active with { State = SessionState.Ready }, idle);
    foreach (string marker in new[] { "[ ! ]", "[ . ]" })
        Equal(active with { State = SessionState.NeedsInput }, CodexTitle.Parse($"{marker} Action Required | {caption}"));
    var index = new SessionIndex();
    var tab = Sample(1, 1, 1);
    Equal(0, index.Update([tab with { Title = idle }]).Rows.Count);
    var first = index.Update([tab with { Title = active }]).Rows.Single();
    Equal(first.Number, index.Update([tab with { Title = idle }]).Rows.Single().Number);
    Equal(null, CodexTitle.Parse($"[ ! ] Action Required | codex | {Guid.Empty} | name"));
}

static void StaleLinks()
{
    SessionTarget target = Sample(1, 1, 1).Target;
    Equal(true, SessionIndex.Matches(target, Sample(1, 2, 1)));
    Equal(false, SessionIndex.Matches(target, Sample(1, 1, 2)));
    Equal(false, SessionIndex.Matches(target, Sample(2, 1, 1)));
    Equal(false, SessionIndex.Matches(target, Sample(1, 1, 1) with { Window = new TerminalWindow(1, 300) }));
    Equal(false, SessionIndex.Matches(target, null));
}

static TerminalSnapshot Sample(int handle, int desktop, int session)
    => new(new TerminalWindow(handle, 100), Id(desktop), new CodexTitle(Id(session).ToString(), "Same name", SessionState.Ready));

static Guid Id(int value) => new(value, 0, 0, new byte[8]);

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"Expected {expected}, got {actual}");
}
