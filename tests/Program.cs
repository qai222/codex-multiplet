using CodexMultiplet;

if (args.Length > 0)
{
    if (args.Length is not (4 or 5) || args[0] != "--check-title")
        throw new ArgumentException("Expected --check-title title name state [id|caption|project]");
    var title = CodexTitle.Parse(args[1]) ?? throw new Exception("Unrecognized Codex title");
    Equal(args[2], title.Name);
    Equal(args[3], title.State.ToString());
    if (args.Length == 5)
        Equal(args[4], title.HasSessionId ? "id" : title.ProjectOnly ? "project" : "caption");
    return 0;
}

var tests = new (string Name, Action Check)[]
{
    ("Codex title formats", TitleFormats),
    ("Explicit state with session name first", NameFirst),
    ("Default Codex titles and state transitions", DefaultTitles),
    ("Default captions stay scoped to their windows", DefaultWindows),
    ("Ordinary and incomplete titles", IgnoreOtherTitles),
    ("One row per tab and duplicate names", OnePerTab),
    ("Stable order and automatic whole-window moves", DesktopMoves),
    ("Consecutive visible numbers on each desktop", VisibleNumbers),
    ("Automatic tab reassociation after source window closes", TabMoves),
    ("Multiple windows showing the same thread", ResumedThreadTwice),
    ("Native identity survives tab reorder", TabIdentity),
    ("Indistinguishable tabs stay blocked", DuplicateTabs),
    ("Unverified captions need evidence", CaptionEvidence),
    ("Interrupted scan and recovery", Recovery),
    ("Default title Unicode and delimiters", UnicodeTitles),
    ("Thread names with Codex prefix", CodexPrefix),
    ("Idle process evidence is scoped and transient", ProcessEvidence),
    ("Unnamed tabs require a matching process", ProjectOnly),
    ("WSL requires isolated launches and foreground Codex", WslForeground),
    ("WSL wrapper discovery and timeout recovery", DiscoveryTests.Run),
    ("Attention shortcuts", AttentionTests.Run),
    ("Stable updates, checksum and existing installations", UpdateTests.Run)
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

static void NameFirst()
{
    const string id = "11111111-2222-4333-8444-55555...";
    const string name = "Review | codex | notes";
    var ready = new CodexTitle(id, name, SessionState.Ready);
    Equal(ready, CodexTitle.Parse($"{name} | codex | Ready | {id}"));
    Equal(ready with { State = SessionState.Running }, CodexTitle.Parse($"● ⠦ {name} | codex | Working | {id}"));
    Equal(ready with { State = SessionState.Running }, CodexTitle.Parse($"{name} | codex | Waiting | {id}"));
    Equal(ready with { State = SessionState.Unknown }, CodexTitle.Parse($"{name} | codex | Future state | {id}"));
    Equal(ready with { Name = "Unnamed", State = SessionState.Running }, CodexTitle.Parse($"⠋ codex | Starting | {id}"));
    foreach (string marker in new[] { "[ ! ]", "[ . ]" })
        Equal(ready with { State = SessionState.NeedsInput },
            CodexTitle.Parse($"{marker} Action Required | {name} | codex | {id}"));
    Equal(null, CodexTitle.Parse($"Review | other | Ready | {id}"));
    Equal(null, CodexTitle.Parse($"Review | codex | Ready | {Guid.Empty}"));
    Equal(null, CodexTitle.Parse("Review | codex | Ready | broken"));
    var tab = Sample(1, 1, 1) with { Title = CodexTitle.Parse($"Review | codex | Ready | {id}")! };
    var index = new SessionIndex();
    var first = index.Update([tab]).Single();
    Equal(false, first.Unverified);
    Equal(id, first.Target.SessionId);
    var renamed = tab with { Title = CodexTitle.Parse($"⠧ New name | codex | Working | {id}")! };
    Equal(first.Target, index.Update([renamed]).Single().Target);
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
    var target = index.Update([first]).Single().Target;
    Equal(target, idle.Target);
    Equal(false, target == second.Target);
    Equal(false, target == (first with { Title = CodexTitle.Parse("Improve sample charts | another")! }).Target);
    var view = index.Update([idle, second]);
    Equal(2, view.Count);
    Equal(1, view[0].Number);
    Equal(2, view[1].Number);
    Equal(2, index.Update([idle, second]).Count);
}

static void IgnoreOtherTitles()
{
    foreach (string shellTitle in new[] { "Ubuntu", "Shell maintenance", "⠸ demo", "[ ! ] Action Required | notes" })
    {
        var candidate = CodexTitle.Parse(shellTitle)!;
        Equal(true, candidate.ProjectOnly);
        var index = new SessionIndex();
        Equal(0, index.Update([Sample(1, 1, 1) with { Title = candidate }]).Count);
    }
    Equal(null, CodexTitle.Parse("user@host: ~/projects"));
    Equal(null, CodexTitle.Parse("editor | /home/user"));
    Equal(null, CodexTitle.Parse($"notes | Ready | {Id(1)} | codex"));
    Equal(null, CodexTitle.Parse("codex | Ready | "));
    Equal(null, CodexTitle.Parse($"codex | Ready | {Guid.Empty}"));
    Equal(null, CodexTitle.Parse("codex | Ready | 11111111-2222-4333..."));
    Equal(null, CodexTitle.Parse("codex | Working ⠋ broken | name"));
    Equal(null, CodexTitle.Parse("codex | Starting ? broken"));
}

static void OnePerTab()
{
    var index = new SessionIndex();
    var view = index.Update([Sample(1, 1, 1), Sample(1, 1, 2) with { TabIndex = 2 }, Sample(2, 1, 3)]);
    Equal(3, view.Count);
    Equal("Same name", view[0].Name);
    Equal("Same name", view[1].Name);
    Equal(Id(1).ToString(), view[0].Target.SessionId);
    Equal(Id(3).ToString(), view[2].Target.SessionId);
    Equal(2, index.Update([Sample(1, 1, 2)]).Single().Number);
    Equal(Id(2).ToString(), index.Update([Sample(1, 1, 2)]).Single().Target.SessionId);
    Equal(0, index.Update([]).Count);
}

static void VisibleNumbers()
{
    var index = new SessionIndex();
    var first = Sample(1, 1, 1);
    var second = Sample(2, 1, 2);
    var third = Sample(3, 1, 3);
    var other = Sample(4, 2, 4);
    index.Update([first, second, third, other]);
    var rows = index.Update([third, other, first]);
    var visible = SessionIndex.VisibleRows(rows, false).ToArray();
    Equal((first.Target, 1), (visible[0].Target, visible[0].Number));
    Equal((third.Target, 2), (visible[1].Target, visible[1].Number));
    Equal((other.Target, 1), (visible[2].Target, visible[2].Number));
    var filtered = SessionIndex.VisibleRows(rows.Select(r => r with { Unverified = r.Target == first.Target }), true);
    Equal((third.Target, 1), (filtered.First().Target, filtered.First().Number));
    var lone = SessionIndex.VisibleRows(index.Update([third]), false).Single();
    Equal((third.Target, 1), (lone.Target, lone.Number));
}

static void DesktopMoves()
{
    var index = new SessionIndex();
    var first = index.Update([Sample(1, 1, 1), Sample(2, 1, 2), Sample(3, 2, 3)]);
    Equal(1, first[0].Number);
    Equal(2, first[1].Number);
    Equal(1, first[2].Number);
    TerminalSnapshot renamed = Sample(2, 1, 2) with { Title = new CodexTitle(Id(2).ToString(), "Renamed", SessionState.Running) };
    Equal(2, index.Update([renamed, Sample(3, 2, 3)])[0].Number);
    var moved = index.Update([Sample(3, 2, 3), Sample(2, 2, 2)]);
    Equal((Id(2), 2), (moved[1].DesktopId, moved[1].Number));
    Equal(2, index.Update([Sample(2, 2, 2)]).Single().Number);
}

static void TabMoves()
{
    var index = new SessionIndex();
    SessionRow original = index.Update([Sample(1, 1, 1)]).Single();
    index.Update([]);
    var refreshed = index.Update([Sample(2, 1, 1)]);
    Equal(false, original.Target == Sample(2, 1, 1).Target);
    Equal(Sample(2, 1, 1).Target, refreshed.Single().Target);
}

static void ResumedThreadTwice()
{
    var index = new SessionIndex();
    var view = index.Update([Sample(1, 1, 1), Sample(2, 1, 1)]);
    Equal(2, view.Count);
    Equal(false, view.Any(row => row.Ambiguous));
}

static void DuplicateTabs()
{
    var index = new SessionIndex();
    var a = Sample(1, 1, 1);
    var b = a with { TabIndex = 1 };
    var rows = index.Update([a, b]);
    Equal(2, rows.Count);
    Equal(true, rows.All(row => row.Ambiguous));
    Equal(false, rows[0].Number == rows[1].Number);
    Equal(false, index.Update([b]).Single().Ambiguous);
}

static void ProcessEvidence()
{
    var idle = Sample(1, 1, 1) with { Title = CodexTitle.Parse("Review | project")!, TabId = "1" };
    var shell = idle with { Window = new(2, 100) };
    var index = new SessionIndex();
    var matches = new HashSet<(nint, CodexTitle)> { (1, idle.Title) };
    var first = index.Update([idle, shell], consoles: matches);
    Equal(false, first[0].Unverified);
    Equal(true, first[1].Unverified);
    Equal(true, index.Update([idle]).Single().Unverified);
    var changed = new HashSet<(nint, CodexTitle)> { (1, idle.Title with { State = SessionState.Running }) };
    Equal(true, index.Update([idle], consoles: changed).Single().Unverified);
    var other = idle with { Title = CodexTitle.Parse("Review | another")! };
    Equal(true, index.Update([other], consoles: matches).Single().Unverified);
    var copy = idle with { TabIndex = 1, TabId = "2" };
    Equal(true, index.Update([idle, copy], consoles: matches).All(row => row.Unverified));
}

static void ProjectOnly()
{
    var tab = Sample(1, 1, 1) with { Title = CodexTitle.Parse("sample")!, TabId = "1" };
    var running = tab with { Title = CodexTitle.Parse("⠋ sample")! };
    var prompt = tab with { Title = CodexTitle.Parse("[ ! ] Action Required | sample")! };
    Equal(tab.Title with { State = SessionState.Running }, running.Title);
    Equal(tab.Title with { State = SessionState.NeedsInput }, prompt.Title);
    var index = new SessionIndex();
    var matches = new HashSet<(nint, CodexTitle)> { (1, tab.Title) };
    Equal(0, index.Update([tab]).Count);
    Equal(0, index.Update([running]).Count);
    Equal(0, index.Update([prompt]).Count);
    var row = index.Update([tab], consoles: matches).Single();
    Equal(false, row.Unverified);
    Equal("sample", row.Name);
    Equal(1, row.Number);
    Equal(0, index.Update([tab]).Count);
    Equal(row, index.Update([tab], consoles: matches).Single());
    Equal(0, index.Update([tab]).Count);
    Equal(0, index.Update([tab]).Count);
    Equal(row with { State = SessionState.NeedsInput }, index.Update([prompt]).Single());
    Equal(0, index.Update([tab]).Count);
    Equal(row with { State = SessionState.Running }, index.Update([running]).Single());
    Equal(0, index.Update([tab]).Count);
    Equal(row, index.Update([tab], consoles: matches).Single());

    Equal(0, index.Update([]).Count);
    Equal(0, index.Update([prompt]).Count);
    Equal(0, index.Update([tab]).Count);
    var rediscovered = index.Update([tab], consoles: matches).Single();
    Equal(2, rediscovered.Number);
    Equal(0, index.Update([prompt with { TabId = "2" }]).Count);
    Equal(0, index.Update([prompt]).Count);
    var unique = index.Update([tab], consoles: matches).Single();
    Equal(3, unique.Number);
    Equal(0, index.Update([tab, tab with { TabIndex = 2, TabId = "2" }], consoles: matches).Count);
    Equal(0, index.Update([prompt]).Count);
    Equal(0, index.Update([tab]).Count);
    Equal(4, index.Update([tab], consoles: matches).Single().Number);
    Equal(0, index.Update([tab, tab with { TabIndex = 2 }], consoles: matches).Count);
    Equal(0, index.Update([prompt]).Count);
    Equal(null, CodexTitle.Parse("user@host: ~/sample"));
}

static void WslForeground()
{
    var host = new DateTime(2026, 1, 1);
    var socket = (host.AddMilliseconds(-4), "socket");
    Equal("socket", WslRelay.Match([host], [socket])[host]);
    Equal(0, WslRelay.Match([host], [(host.AddMilliseconds(-80), "old")]).Count);
    Equal(0, WslRelay.Match([host, host.AddMilliseconds(60)], [socket]).Count);
    Equal(0, WslRelay.Match([host], [socket, (host.AddMilliseconds(60), "second")]).Count);

    const string shell = "92 (my shell) S 91 92 92 34821 101";
    const string live = "101 (codex) S 92 101 92 34821 101";
    Equal(true, WslRelay.Foreground(shell, "91", pid => pid == 101 ? live : ""));
    Equal(false, WslRelay.Foreground(shell, "90", _ => live));
    foreach (var invalid in new[] { "", "101 (codex)", live.Replace("codex", "bash"),
        live.Replace("34821", "34822"), live.Replace(" S ", " T "), live + "0" })
        Equal(false, WslRelay.Foreground(shell, "91", _ => invalid));
    Equal(false, WslRelay.Foreground(shell.Replace("34821", "0"), "91", _ => live));
}

static void CaptionEvidence()
{
    var index = new SessionIndex();
    var idle = Sample(1, 1, 1) with { Title = CodexTitle.Parse("Editor | sample")! };
    var active = idle with { Title = CodexTitle.Parse("⠦ Editor | sample")! };
    var initial = index.Update([idle]).Single();
    Equal(SessionState.Ready, initial.State);
    Equal(true, initial.Unverified);
    var running = index.Update([active]).Single();
    Equal(SessionState.Running, running.State);
    Equal(false, running.Unverified);
    var confirmed = index.Update([idle]).Single();
    Equal(running.Number, confirmed.Number);
    Equal(SessionState.Ready, confirmed.State);
    Equal(false, confirmed.Unverified);
    Equal(true, index.Update([idle with { Window = new(2, 100) }]).Single().Unverified);
    Equal(true, index.Update([idle]).Single().Unverified);
    Equal(true, index.Update([active, idle with { TabIndex = 3 }]).All(row => row.Ambiguous));
}

static void Recovery()
{
    var index = new SessionIndex();
    var idle = Sample(2, 1, 1) with { Title = CodexTitle.Parse("Codex | sample")! };
    var active = idle with { Title = CodexTitle.Parse("⠦ Codex | sample")! };
    var approval = idle with { Title = CodexTitle.Parse("[ ! ] Action Required | Codex | sample")! };
    var first = index.Update([active]).Single();
    Equal(first.Number, index.Update([idle]).Single().Number);
    var inaccessible = new HashSet<TerminalWindow> { idle.Window };
    for (int i = 0; i < 4; i++)
        Equal(0, index.Update([], unavailable: inaccessible).Count);
    var recovered = index.Update([idle]).Single();
    Equal(first.Number, recovered.Number);
    Equal(false, recovered.Unverified);
    Equal(SessionState.NeedsInput, index.Update([approval]).Single().State);
    index.Update([]);
    Equal(true, index.Update([idle]).Single().Unverified);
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
    Equal(true, new SessionIndex().Update([idle]).Single().Unverified);
}

static void CodexPrefix()
{
    foreach (string name in new[] { "Codex | review", "Codex | Waiting for results" })
    {
        string caption = $"{name} | lab";
        var active = CodexTitle.Parse($"⠹ {caption}")!;
        Equal(name, active.Name);
        Equal(false, active.HasSessionId);
        Equal(SessionState.Running, active.State);
        var idle = CodexTitle.Parse(caption)!;
        Equal(active with { State = SessionState.Ready }, idle);
        foreach (string marker in new[] { "[ ! ]", "[ . ]" })
            Equal(active with { State = SessionState.NeedsInput }, CodexTitle.Parse($"{marker} Action Required | {caption}"));
        var index = new SessionIndex();
        var tab = Sample(1, 1, 1);
        Equal(true, index.Update([tab with { Title = idle }]).Single().Unverified);
        var first = index.Update([tab with { Title = active }]).Single();
        Equal(first.Number, index.Update([tab with { Title = idle }]).Single().Number);
        var prompt = CodexTitle.Parse($"[ ! ] Action Required | {caption}")!;
        var waiting = index.Update([tab with { Title = prompt }]).Single();
        Equal(first.Target, waiting.Target);
        Equal(first.Number, waiting.Number);
        Equal(SessionState.NeedsInput, waiting.State);
    }
    Equal(null, CodexTitle.Parse($"[ ! ] Action Required | codex | {Guid.Empty} | name"));
}

static void TabIdentity()
{
    var index = new SessionIndex();
    var first = Sample(1, 1, 1) with { TabId = "3.21" };
    var second = first with { TabId = "3.22", TabIndex = 2 };
    var rows = index.Update([first, second]);
    Equal(false, rows.Any(r => r.Ambiguous));
    Equal("Same name (tab 3)", rows[1].Name);
    Equal(false, rows[0].Target == rows[1].Target);
    var swapped = index.Update([second with { TabIndex = 0 }, first with { TabIndex = 2 }]);
    Equal(rows[1].Target, swapped[0].Target);
    Equal(rows[1].Number, swapped[0].Number);
    Equal(false, rows[0].Target == (first with { Window = new(1, 300) }).Target);
    Equal(true, index.Update([first, second with { TabId = null }]).All(r => r.Ambiguous));
    Equal(true, index.Update([first, second with { TabId = first.TabId }]).All(r => r.Ambiguous));

    var prompt = CodexTitle.Parse("[ ! ] Action Required | Review | lab")!;
    var pending = index.Update([first with { Title = prompt }, second with { Title = prompt }]).ToArray();
    var cycle = new AttentionCycle();
    Equal(pending[0], cycle.Next(pending, false));
    Equal(pending[1], cycle.Next(pending, false));
    var idle = CodexTitle.Parse("Review | lab")!;
    Equal(false, index.Update([first with { Title = idle }]).Single().Unverified);
    Equal(true, index.Update([first with { Title = idle, TabId = "3.23" }]).Single().Unverified);
}

static TerminalSnapshot Sample(int handle, int desktop, int session)
    => new(new TerminalWindow(handle, 100), Id(desktop), new CodexTitle(Id(session).ToString(), "Same name", SessionState.Ready));

static Guid Id(int value) => new(value, 0, 0, new byte[8]);

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"Expected {expected}, got {actual}");
}
