using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CodexMultiplet;

internal sealed partial class TrackerForm
{
    private const string Settings = @"HKEY_CURRENT_USER\Software\CodexMultiplet";
    private const string WindowsTheme = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const int PageSize = 10;

    private sealed record Palette(Color Surface, Color Bar, Color Line, Color Ink, Color Dim, Color Number,
        Color Blue, Color Hover, Color Warm, Color Amber, Color Edge);

    private static Color Rgb(int rgb) => Color.FromArgb(255, Color.FromArgb(rgb));
    private static readonly Palette Light = new(Rgb(0xffffff), Rgb(0xf5f7fa), Rgb(0xe7edf2), Rgb(0x182537),
        Rgb(0x576678), Rgb(0x617089), Rgb(0x1261ab), Rgb(0xe6f2ff), Rgb(0xfff5db), Rgb(0x935100), Rgb(0xb4c0cd));
    private static readonly Palette Dark = new(Rgb(0x1e232b), Rgb(0x282e38), Rgb(0x2d3540), Rgb(0xf2f5fa),
        Rgb(0xb3bfce), Rgb(0x9baec6), Rgb(0x80c0ff), Rgb(0x263f5a), Rgb(0x3d3224), Rgb(0xffca72), Rgb(0x151b23));
    private Palette colors = Light;
    private string theme = "System";

    private Font normal = null!, strong = null!, small = null!, smallStrong = null!, symbols = null!;
    private int fontDpi;
    private readonly ToolTip hints = new();
    private readonly CheckBox topmost = new() { Appearance = Appearance.Button };
    private readonly Button options = new(), minimize = new(), close = new();
    private readonly ToolStripDropDown menu = new() { Padding = Padding.Empty, AutoSize = false };
    private readonly Panel actions = new();
    private readonly Button update = new() { Visible = false };
    private readonly Button refresh = new() { Text = "↻  Refresh", AccessibleName = "Refresh" };
    private readonly CheckBox verifiedOnly = new() { Appearance = Appearance.Button, AccessibleName = "Hide unconfirmed tabs" };
    private readonly CheckBox headers = new() { Appearance = Appearance.Button, AccessibleName = "Show column headers" };
    private readonly Label themeLabel = new() { Text = "Theme", TextAlign = ContentAlignment.MiddleLeft };
    private readonly Button[] themes = [new() { Text = "System" }, new() { Text = "Light" }, new() { Text = "Dark" }];
    private readonly Label status = new() { Text = "Looking for Codex tabs…", TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };

    private sealed class SessionGrid : DataGridView
    {
        public SessionGrid() => DoubleBuffered = true;
    }

    private readonly SessionGrid grid = new()
    {
        Name = "SessionList", AccessibleName = "Codex sessions", ReadOnly = true,
        AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false, AllowUserToResizeColumns = false,
        RowHeadersVisible = false, ColumnHeadersVisible = false, MultiSelect = false,
        BorderStyle = BorderStyle.None, CellBorderStyle = DataGridViewCellBorderStyle.None,
        ScrollBars = ScrollBars.Vertical, EnableHeadersVisualStyles = false,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
    };
    private (int Row, bool Desktop) hover = (-1, false);
    private int Px(int value) => (int)Math.Round(value * DeviceDpi / 96d);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    // Keep taskbar minimize/restore available with the custom caption.
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.Style |= 0x20000; // WS_MINIMIZEBOX
            return parameters;
        }
    }

    private void InitializeNavigator()
    {
        Text = "Codex Multiplet";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = false;
        DoubleBuffered = true;

        Controls.AddRange([grid, topmost, options, minimize, close, status]);
        ConfigureCaption(topmost, "Always on top", "\uE718");
        ConfigureCaption(options, "Options", "\uE712");
        ConfigureCaption(minimize, "Minimize", "\uE921");
        ConfigureCaption(close, "Close", "\uE8BB");
        minimize.Click += (_, _) => WindowState = FormWindowState.Minimized;
        close.Click += (_, _) => Close();
        options.Click += (_, _) =>
        {
            Activate();
            LayoutMenu();
            menu.Show(this, new Point(options.Right - menu.Width, options.Bottom));
        };
        options.Paint += (_, e) =>
        {
            if (update.Tag == null) return;
            using var ink = new SolidBrush(colors.Blue);
            e.Graphics.FillEllipse(ink, options.Width - Px(8), Px(3), Px(5), Px(5));
        };

        foreach (var label in new[] { "Desktop", "#", "Session", "State" })
            grid.Columns.Add(new DataGridViewLinkColumn
            {
                HeaderText = label, TrackVisitedState = false, SortMode = DataGridViewColumnSortMode.NotSortable
            });
        grid.Columns[2].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        grid.CellPainting += PaintCell;
        grid.MouseMove += (_, e) => SetHover(e.Location);
        grid.MouseLeave += (_, _) => SetHover(new Point(-1, -1));
        grid.Scroll += (_, _) => SetHover(grid.PointToClient(Cursor.Position));
        status.TextChanged += (_, _) => LayoutNavigator();
        bool minimized = false;
        Resize += (_, _) =>
        {
            bool restore = minimized && WindowState == FormWindowState.Normal;
            minimized = WindowState == FormWindowState.Minimized;
            if (restore) BeginInvoke(LayoutNavigator);
        };
        ResizeEnd += (_, _) => LayoutNavigator();
        DpiChanged += (_, _) => BeginInvoke(LayoutNavigator);

        actions.Controls.AddRange([refresh, verifiedOnly, headers, update, themeLabel, .. themes]);
        menu.Items.Add(new ToolStripControlHost(actions) { AutoSize = false, Margin = new Padding(1) });
        menu.Opened += (_, _) =>
        {
            // The popup has its own DPI context and may have moved to a different screen.
            LayoutMenu();
            SetMenuFonts();
        };
        actions.Paint += (_, e) =>
        {
            using var line = new Pen(colors.Line);
            e.Graphics.DrawLine(line, Px(4), themeLabel.Top - 1, actions.Width - Px(4), themeLabel.Top - 1);
        };
        foreach (var check in new[] { headers, verifiedOnly })
        {
            void SetLabel() => check.Text = (check.Checked ? "✓  " : "     ") + check.AccessibleName;
            SetLabel();
            check.CheckedChanged += (_, _) => SetLabel();
        }
        headers.Checked = ReadSetting(Settings, "Headers") is 1;
        headers.CheckedChanged += (_, _) =>
        {
            menu.Close();
            SaveSetting("Headers", headers.Checked ? 1 : 0);
            LayoutNavigator();
        };
        if (ReadSetting(Settings, "Theme") is string saved && saved is "Light" or "Dark") theme = saved;
        foreach (Button choice in themes)
        {
            choice.Click += (_, _) =>
            {
                theme = choice.Text;
                SaveSetting("Theme", theme);
                ApplyTheme();
            };
        }
        ApplyTheme();
        LayoutNavigator();
    }

    private void ConfigureCaption(ButtonBase button, string name, string glyph)
    {
        button.AccessibleName = name;
        button.Text = glyph;
        hints.SetToolTip(button, name);
    }

    private static bool SettingsUnavailable(Exception error)
        => error is UnauthorizedAccessException or IOException or System.Security.SecurityException;

    private static object? ReadSetting(string key, string name)
    {
        try { return Registry.GetValue(key, name, null); }
        catch (Exception error) when (SettingsUnavailable(error)) { return null; }
    }

    private static void SaveSetting(string name, object value)
    {
        try { Registry.SetValue(Settings, name, value); }
        catch (Exception error) when (SettingsUnavailable(error)) { } // Preferences remain active until exit.
    }

    private void ApplyTheme()
    {
        colors = theme == "Dark" || theme == "System" && ReadSetting(WindowsTheme, "AppsUseLightTheme") is 0 ? Dark : Light;
        BackColor = grid.BackgroundColor = menu.BackColor = colors.Edge;
        actions.BackColor = status.BackColor = colors.Surface;
        themeLabel.ForeColor = status.ForeColor = colors.Dim;
        foreach (ButtonBase button in Controls.OfType<ButtonBase>().Concat(actions.Controls.OfType<ButtonBase>()))
        {
            bool caption = button.Parent == this;
            bool selected = button.Text == theme;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = selected ? 1 : 0;
            button.FlatAppearance.BorderColor = colors.Blue;
            button.FlatAppearance.MouseOverBackColor = button.FlatAppearance.CheckedBackColor = colors.Hover;
            button.FlatAppearance.MouseDownBackColor = colors.Line;
            button.BackColor = selected ? colors.Hover : caption ? colors.Bar : colors.Surface;
            button.ForeColor = selected || button == topmost && topmost.Checked ? colors.Blue : caption ? colors.Dim : colors.Ink;
        }
        Invalidate(true);
        actions.Invalidate(true);
    }

    private void LayoutMenu()
    {
        int extra = update.Tag == null ? 0 : 29;
        menu.Size = new Size(Px(198), Px(160 + extra));
        menu.Items[0].Size = actions.Size = new Size(menu.Width - 2, menu.Height - 2);
        int y = 4;
        foreach (var item in new ButtonBase[] { refresh, verifiedOnly, headers, update })
        {
            item.TextAlign = ContentAlignment.MiddleLeft;
            item.Padding = new Padding(Px(4), 0, 0, 0);
            item.SetBounds(Px(4), Px(y), Px(188), Px(29));
            y += 29;
        }
        themeLabel.SetBounds(Px(9), Px(96 + extra), Px(170), Px(22));
        for (int i = 0; i < themes.Length; i++)
            themes[i].SetBounds(Px(9 + 60 * i), Px(122 + extra), Px(58), Px(26));
    }

    private void SetMenuFonts()
    {
        foreach (Control item in actions.Controls)
            item.Font = item == themeLabel ? smallStrong : themes.Contains(item) ? small : normal;
    }

    private void ScaleFonts()
    {
        if (fontDpi == DeviceDpi) return;
        fontDpi = DeviceDpi;
        Font[] old = [normal, strong, small, smallStrong, symbols];
        Font Scaled(string family, int size) => new(family, size * DeviceDpi / 96f, GraphicsUnit.Pixel);
        Font = normal = Scaled("Segoe UI", 13);
        strong = Scaled("Segoe UI Semibold", 13);
        status.Font = small = Scaled("Segoe UI", 12);
        smallStrong = Scaled("Segoe UI Semibold", 12);
        symbols = Scaled("Segoe Fluent Icons", 12);
        foreach (ButtonBase button in Controls.OfType<ButtonBase>()) button.Font = symbols;
        SetMenuFonts();
        foreach (var font in old) font?.Dispose();
    }

    private void LayoutNavigator()
    {
        if (WindowState == FormWindowState.Minimized) return;
        SuspendLayout();
        ScaleFonts();
        int width = Px(380), bar = Px(32), height = Px(26);
        int x = width - Px(5);
        foreach (var button in new ButtonBase[] { close, minimize, options, topmost })
        {
            x -= Px(29);
            button.SetBounds(x, Px(4), Px(29), Px(25));
            x -= Px(2);
        }
        grid.ColumnHeadersVisible = headers.Checked;
        grid.ColumnHeadersHeight = Px(22);
        grid.Columns[0].Width = Px(113);
        grid.Columns[1].Width = Px(28);
        grid.Columns[3].Width = Px(75);
        grid.RowTemplate.Height = height;
        foreach (DataGridViewRow row in grid.Rows)
            if (row.Height != height) row.Height = height;
        int listHeight = height * Math.Min(PageSize, grid.RowCount) + (headers.Checked ? grid.ColumnHeadersHeight : 0);
        grid.SetBounds(1, bar + 1, width - 2, listHeight);
        status.Padding = new Padding(Px(8), Px(4), Px(8), Px(4));
        int message = status.Text.Length == 0 ? 0 : Math.Max(height, status.GetPreferredSize(new Size(width - 2, 0)).Height);
        status.SetBounds(1, grid.Bottom, width - 2, message);
        ClientSize = new Size(width, bar + listHeight + message + 2);
        if (Visible)
        {
            Rectangle area = Screen.FromControl(this).WorkingArea;
            if (Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
        }
        ResumeLayout();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var bar = new Rectangle(1, 1, ClientSize.Width - 2, Px(32) - 1);
        using var fill = new SolidBrush(colors.Bar);
        e.Graphics.FillRectangle(fill, bar);
        if (Icon != null) e.Graphics.DrawIcon(Icon, new Rectangle(Px(9), Px(8), Px(17), Px(17)));
        bar.X = Px(32);
        TextRenderer.DrawText(e.Graphics, Text, strong, bar, colors.Ink, TextFlags);
    }

    private void SetHover(Point point)
    {
        var hit = grid.HitTest(point.X, point.Y);
        var next = (hit.RowIndex, hit.ColumnIndex == 0);
        if (hover == next) return;
        hover = next;
        grid.Cursor = hover.Row >= 0 ? Cursors.Hand : Cursors.Default;
        grid.Invalidate();
    }

    private const TextFormatFlags TextFlags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
        TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private void PaintCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.ColumnIndex < 0 || e.Graphics is not { } g) return;
        e.Handled = true;
        int col = e.ColumnIndex;
        bool header = e.RowIndex < 0;
        bool over = !header && hover.Row == e.RowIndex && hover.Desktop == (col == 0);
        var row = header ? null : grid.Rows[e.RowIndex].Tag as SessionRow;
        bool input = row is { State: SessionState.NeedsInput, Ambiguous: false };
        bool running = row is { State: SessionState.Running, Ambiguous: false };
        Rectangle box = e.CellBounds;
        using var fill = new SolidBrush(header ? colors.Bar : over ? colors.Hover : input ? colors.Warm : colors.Surface);
        g.FillRectangle(fill, box);
        fill.Color = colors.Line;
        g.FillRectangle(fill, box.Left, box.Bottom - 1, box.Width, 1);
        var flags = TextFlags;
        Color ink = colors.Dim;
        Font font = small;
        int pad = col == 0 ? Px(9) : col == 3 ? Px(6) : 0;
        if (col == 1) flags |= TextFormatFlags.HorizontalCenter;
        if (header) font = smallStrong;
        else if (col == 1) ink = colors.Number;
        else if (col == 2)
        {
            ink = colors.Ink;
            font = input ? strong : normal;
        }
        else if (col == 3 && row != null && !row.Ambiguous)
        {
            ink = input ? colors.Amber : running ? colors.Blue : colors.Dim;
            if (input) font = smallStrong;
            int size = Px(input ? 12 : 7);
            var dot = new Rectangle(box.Left + Px(input ? 4 : 6), box.Top + (box.Height - size) / 2, size, size);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (running || input)
            {
                fill.Color = ink;
                g.FillEllipse(fill, dot);
                if (input) TextRenderer.DrawText(g, "!", smallStrong, dot, colors.Warm, TextFlags | TextFormatFlags.HorizontalCenter);
            }
            else
            {
                using var outline = new Pen(ink, Px(1));
                g.DrawEllipse(outline, dot);
            }
            g.SmoothingMode = SmoothingMode.None;
            pad = Px(input ? 21 : 19);
        }
        if (over && col != 3) ink = colors.Blue;
        if (grid.Focused && grid.CurrentCellAddress == new Point(col, e.RowIndex) && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, box, ink, colors.Surface);
        box.X += pad;
        box.Width -= pad + (col == 0 || col == 2 ? Px(3) : 0);
        TextRenderer.DrawText(g, e.FormattedValue?.ToString(), font, box, ink, flags);
    }

    private void DisposeNavigator()
    {
        menu.Dispose();
        hints.Dispose();
        normal.Dispose();
        strong.Dispose();
        small.Dispose();
        smallStrong.Dispose();
        symbols.Dispose();
    }
}
