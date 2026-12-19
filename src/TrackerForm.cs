namespace CodexMultiplet;

internal sealed class TrackerForm : Form
{
    private readonly WindowsDesktop desktops;
    private readonly TerminalWorker worker = new();
    private readonly AttentionCycle attention = new();
    private AttentionHotKeys? hotKeys;
    private readonly CheckBox unverified = new() { Text = "Include unverified titles", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly SessionIndex index = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 2000 };
    private readonly Label status = new() { AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(0, 7, 0, 0) };
    private readonly Button refresh = new() { Text = "Refresh", AutoSize = true };
    private readonly CheckBox topmost = new() { Text = "Always on top", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly DataGridView grid = new()
    {
        Name = "SessionList",
        AccessibleName = "Codex sessions",
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        RowHeadersVisible = false,
        MultiSelect = false,
        BackgroundColor = SystemColors.Window,
        BorderStyle = BorderStyle.FixedSingle,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCellsExceptHeaders
    };

    private IReadOnlyList<DisplayRow> displayed = [];
    private bool navigationInProgress;
    private Task<bool>? scanning;
    private string? setupMessage;

    private sealed record DisplayRow(SessionRow Session, string DesktopName);

    public TrackerForm(WindowsDesktop desktops)
    {
        this.desktops = desktops;


        Text = "Codex Multiplet";
        ClientSize = new Size(620, 290);
        MinimumSize = new Size(500, 180);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;

        var toolbar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        toolbar.Controls.AddRange([refresh, topmost, unverified]);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(10), ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(toolbar, 0, 0);
        layout.Controls.Add(grid, 0, 1);
        layout.Controls.Add(status, 0, 2);
        Controls.Add(layout);

        grid.Columns.Add(MakeLink("Desktop", 105));
        grid.Columns.Add(MakeLink("Session #", 75));
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Codex session name", MinimumWidth = 165, FillWeight = 190,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "State", MinimumWidth = 95, FillWeight = 90,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });

        refresh.Click += async (_, _) => await RefreshAsync();
        unverified.CheckedChanged += async (_, _) => await RefreshAsync();
        topmost.CheckedChanged += (_, _) => TopMost = topmost.Checked;
        timer.Tick += async (_, _) => await RefreshAsync();
        grid.CellContentClick += async (_, args) => await FollowLinkAsync(args.RowIndex, args.ColumnIndex);
        grid.KeyDown += async (_, args) =>
        {
            if (args.KeyCode == Keys.Enter && grid.CurrentCell is { ColumnIndex: 0 or 1 } cell)
            {
                args.SuppressKeyPress = true;
                await FollowLinkAsync(cell.RowIndex, cell.ColumnIndex);
            }
        };
    }

    protected override void OnHandleCreated(EventArgs args)
    {
        base.OnHandleCreated(args);
        hotKeys = new AttentionHotKeys(Handle);
    }

    protected override void OnHandleDestroyed(EventArgs args)
    {
        hotKeys?.Dispose();
        hotKeys = null;
        base.OnHandleDestroyed(args);
    }

    protected override void WndProc(ref Message message)
    {
        if (hotKeys is not null && hotKeys.TryHandle(ref message, out bool backwards))
        {
            _ = NavigateAsync(null, desktopOnly: false, backwards);
            return;
        }
        base.WndProc(ref message);
    }

    protected override async void OnShown(EventArgs args)
    {
        base.OnShown(args);
        if (!desktops.Pin(Handle))
            setupMessage = "In Task View, choose ‘Show this window on all desktops’ for Multiplet.";
        timer.Start();
        await RefreshAsync();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            worker.Dispose();
        }
        base.Dispose(disposing);
    }

    private Task<bool> RefreshAsync()
    {
        if (navigationInProgress || IsDisposed)
            return Task.FromResult(false);
        if (scanning is not { IsCompleted: false })
            scanning = ScanAsync();
        return scanning;
    }

    private async Task<bool> ScanAsync()
    {
        try
        {
            var (snapshots, unavailable) = await worker.Run(t => (t.Scan(), t.Unavailable));
            if (IsDisposed)
                return false;
            var byId = desktops.ReadDesktops().ToDictionary(desktop => desktop.Id);
            SessionView view = index.Update(snapshots, unverified.Checked, unavailable);
            DisplayRow[] rows = view.Rows
                .OrderBy(row => byId.GetValueOrDefault(row.DesktopId)?.Index ?? int.MaxValue)
                .ThenBy(row => row.Number)
                .Select(row => new DisplayRow(row, byId.GetValueOrDefault(row.DesktopId)?.Name ?? "Desktop unavailable"))
                .ToArray();
            if (!displayed.SequenceEqual(rows))
                RenderRows(rows);

            var notices = new List<string?> { hotKeys?.Warning, setupMessage };
            if (unavailable.Count > 0)
                notices.Add($"Couldn’t read {unavailable.Count} Terminal window(s). Try Refresh.");
            if (rows.Any(r => r.Session.Ambiguous))
                notices.Add("Duplicate sessions or titles. Move matching tabs into separate windows.");
            if (view.HiddenTitles > 0)
                notices.Add($"{view.HiddenTitles} unverified title(s) hidden. Enable Include unverified titles to show them.");
            else if (rows.Length == 0)
                notices.Add("No matching tabs. Check the Codex title settings in the README.");
            status.Text = string.Join(Environment.NewLine, notices.Where(x => x != null));
            return true;
        }
        catch (Exception error) when (IntegrationError(error))
        {
            if (!IsDisposed)
                status.Text = "Couldn’t update the session list. Try Refresh.";
            return false;
        }
    }

    private static bool IntegrationError(Exception error) => error is InvalidOperationException or TimeoutException
        or System.Runtime.InteropServices.COMException or UnauthorizedAccessException;

    private void RenderRows(DisplayRow[] rows)
    {
        SessionTarget? previouslySelected = grid.CurrentRow?.Tag is SessionRow row ? row.Target : null;
        int column = grid.CurrentCell?.ColumnIndex ?? 0;
        grid.Rows.Clear();
        foreach (DisplayRow display in rows)
        {
            SessionRow session = display.Session;
            int rowIndex = grid.Rows.Add(display.DesktopName, session.Number.ToString(), session.Name,
                session.Ambiguous ? "Ambiguous" : session.Unverified ? "Unverified" : StateLabel(session.State));
            DataGridViewRow viewRow = grid.Rows[rowIndex];
            viewRow.Tag = session;
            viewRow.Cells[0].ToolTipText = $"Switch to {display.DesktopName}";
            viewRow.Cells[1].ToolTipText = session.Ambiguous ? "Move matching tabs into separate windows" : $"Open {session.Name}";
            if (session.Target == previouslySelected)
                grid.CurrentCell = viewRow.Cells[column];
        }
        displayed = rows;
    }

    private Task FollowLinkAsync(int rowIndex, int column)
    {
        if (rowIndex < 0 || rowIndex >= grid.Rows.Count ||
            column is not (0 or 1) || grid.Rows[rowIndex].Tag is not SessionRow row)
            return Task.CompletedTask;
        return NavigateAsync(row, column == 0);
    }

    private async Task NavigateAsync(SessionRow? row, bool desktopOnly, bool backwards = false)
    {
        if (navigationInProgress || IsDisposed)
            return;
        bool shortcut = row is null;
        Task<bool>? pending = shortcut ? RefreshAsync() : scanning;
        navigationInProgress = true;
        refresh.Enabled = unverified.Enabled = false;
        try
        {
            if ((pending != null && !await pending) || IsDisposed)
                return;
            row ??= attention.Next(displayed.Select(r => r.Session).ToArray(), backwards);
            if (row is null)
            {
                status.Text = "No unambiguous sessions need input.";
                return;
            }
            if (desktopOnly)
            {
                if (!await desktops.SwitchAsync(row.DesktopId))
                    status.Text = "Couldn’t switch to that desktop. Try Refresh.";
                return;
            }
            if (row.Ambiguous)
            {
                status.Text = "Multiple tabs match. Move them into separate windows first.";
                return;
            }
            var target = row.Target;
            var current = await worker.Run(t => t.Read(target));
            if (IsDisposed)
                return;
            if (!SessionIndex.Matches(target, current) || current is null || (shortcut && current.Title.State != SessionState.NeedsInput))
            {
                status.Text = "The tab changed or is no longer unique. Try Refresh.";
                return;
            }
            if (!await desktops.SwitchAsync(current.DesktopId))
            {
                status.Text = "Couldn’t switch to the session’s desktop. Try Refresh.";
                return;
            }
            if (IsDisposed)
                return;
            TerminalWindows.Focus(target.Window);
            if (!await worker.Run((t, token) => t.Select(target, current.DesktopId, shortcut, token)))
            {
                status.Text = "Couldn’t select that tab. Check for duplicate or changed titles.";
                return;
            }
            for (int attempt = 0; attempt < 10 && !IsDisposed; attempt++)
            {
                if (WindowsDesktop.GetCurrentDesktopId() != current.DesktopId)
                    break;
                if (TerminalWindows.Focus(target.Window))
                {
                    // A slow accessibility provider may have yielded long enough
                    // for the user to switch away. Do not steal focus back.
                    bool selected = await worker.Run(t => t.IsSelected(target, current.DesktopId));
                    if (selected && WindowsDesktop.GetCurrentDesktopId() == current.DesktopId &&
                        TerminalWindows.IsFocused(target.Window))
                        return;
                    break;
                }
                await Task.Delay(60);
            }
            if (!IsDisposed)
                status.Text = "Couldn’t confirm tab focus. Check Windows Terminal.";
        }
        catch (TimeoutException)
        {
            if (!IsDisposed)
                status.Text = "Timed out waiting for Terminal. An action already sent may still finish.";
        }
        catch (Exception error) when (IntegrationError(error))
        {
            if (!IsDisposed)
                status.Text = "Windows Terminal or virtual desktops are unavailable. Try Refresh.";
        }
        finally
        {
            navigationInProgress = false;
            if (!IsDisposed)
                refresh.Enabled = unverified.Enabled = true;
        }
    }

    private static DataGridViewLinkColumn MakeLink(string label, int width) => new()
    {
        HeaderText = label,
        MinimumWidth = width,
        FillWeight = width,
        SortMode = DataGridViewColumnSortMode.NotSortable,
        TrackVisitedState = false
    };

    private static string StateLabel(SessionState state) => state switch
    {
        SessionState.Ready => "Ready",
        SessionState.Running => "Running",
        SessionState.NeedsInput => "Needs input",
        _ => "Unknown"
    };
}
