using System.Runtime.InteropServices;

sealed class Viewer : GlassWindow
{
    readonly TrayApp app;
    readonly LensText output = new()
    {
        Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, TabStop = true,
        BackColor = Color.FromArgb(242, 249, 248), ForeColor = LensPaint.Ink, HideSelection = false, AccessibleName = "译文"
    };
    readonly GlassButton pause, marker, regionLock;
    readonly GlassHint hint = new();
    readonly Font heading = new("Microsoft YaHei UI", 10, FontStyle.Bold);
    string status = "";
    string original = "";
    bool failed;

    protected override bool ShowWithoutActivation => true;

    public Viewer(TrayApp app)
    {
        this.app = app;
        Text = "屏译";
        Resizable = true;
        ClientSize = new Size(444, 196);
        MinimumSize = new Size(365, 173);

        regionLock = AddButton("锁定选区", new(310, 11, 34, 32), app.ToggleLock, "\uE785");
        regionLock.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        var settings = AddButton("设置", new(352, 11, 34, 32), app.ShowSettings, "\uE713");
        var close = AddButton("关闭", new(394, 11, 34, 32), Close, "\uE711");
        settings.Anchor = close.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        marker = new GlassButton { IsSwitch = true, Text = "显示选区标记", AccessibleName = "显示选区标记",
            Bounds = new Rectangle(18, 152, 44, 26), Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
        marker.Click += (_, _) => app.Change(app.Options with { Marker = !app.Options.Marker });
        Controls.Add(marker);
        pause = AddButton("暂停", new(242, 147, 80, 36), app.TogglePause);
        var pick = AddButton("重选区域", new(330, 147, 98, 36), app.SelectArea);
        pause.Anchor = pick.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        pick.Selected = true;

        output.Bounds = new Rectangle(24, 60, 396, 72);
        output.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(output);
        void Explain(Control control, string text)
        {
            control.MouseHover += (_, _) => hint.Present(text, Cursor.Position, 2300);
            control.MouseLeave += (_, _) => hint.Hide();
        }
        regionLock.MouseHover += (_, _) => hint.Present(app.Options.Locked ? "解锁选区" : "锁定选区，边框允许穿透", Cursor.Position, 2000);
        regionLock.MouseLeave += (_, _) => hint.Hide();
        Explain(settings, "设置");
        Explain(close, "停止监控并关闭");
        Explain(output, "Ctrl + C 复制  ·  Ctrl + 滚轮调整字号");
        VisibleChanged += (_, _) => { if (!Visible) hint.Hide(); };
        output.MouseWheel += (_, e) =>
        {
            if (ModifierKeys != Keys.Control) return;
            if (e is HandledMouseEventArgs wheel) wheel.Handled = true;
            int size = Math.Clamp(app.Options.FontSize + Math.Sign(e.Delta), 10, 24);
            if (size != app.Options.FontSize) app.Change(app.Options with { FontSize = size });
        };
        output.Resize += (_, _) => UpdateScrollBar();
        ApplyPreferences();
    }

    public void ApplyPreferences()
    {
        var p = app.Options;
        TopMost = p.Pinned;
        regionLock.Text = p.Locked ? "解锁选区" : "锁定选区";
        regionLock.Symbol = p.Locked ? "\uE72E" : "\uE785";
        regionLock.Selected = p.Locked;
        regionLock.Invalidate();
        marker.Selected = p.Marker;
        marker.Invalidate();
        if (Math.Abs(output.Font.Size - p.FontSize) > 0.01)
        {
            var old = output.Font;
            output.Font = new Font("Microsoft YaHei UI", p.FontSize);
            if (old != Font) old.Dispose();
        }
        output.TextAlign = p.Centered ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        RenderTranslation();
    }

    void RenderTranslation()
    {
        string text = app.Options.SmartLayout && !failed ? TranslationLayout.Format(original) : original;
        text = text.ReplaceLineEndings("\r\n");
        if (output.Text != text)
        {
            output.Text = text;
            output.SelectionStart = 0;
        }
        UpdateScrollBar();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var dot = new SolidBrush(failed ? Color.Salmon : app.Running ? Mint : Muted);
        g.FillEllipse(dot, Px(20), Px(23), Px(8), Px(8));
        DrawText(g, "屏译", heading, ForeColor, 35, 13, 48, 28);
        DrawText(g, status, Font, Muted, 86, 13, 164, 28);
        var well = Rectangle.Inflate(output.Bounds, Px(10), Px(7));
        using var fill = new SolidBrush(Color.FromArgb(138, 242, 249, 248));
        using var rim = new Pen(Color.FromArgb(178, Color.White), 1.5f);
        g.FillRoundedRectangle(fill, well, new Size(Px(24), Px(24)));
        g.DrawRoundedRectangle(rim, well, new Size(Px(24), Px(24)));
        LensPaint.Text(g, "选区标记", Font, Muted, new Rectangle(Px(70), Height - Px(46), Px(88), Px(30)));
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != (Keys.Control | Keys.C) || output.TextLength == 0)
            return base.ProcessCmdKey(ref msg, keyData);
        try
        {
            Clipboard.SetText(output.SelectionLength > 0 ? output.SelectedText : output.Text);
            hint.Present("已复制", PointToScreen(output.Location), 900);
        }
        catch (ExternalException) { hint.Present("剪贴板正忙，请重试", PointToScreen(output.Location), 1200); }
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            hint.Dispose();
            heading.Dispose();
            if (output.Font != Font) output.Font.Dispose();
        }
        base.Dispose(disposing);
    }

    public void PlaceNear(Rectangle region)
    {
        var area = Screen.FromRectangle(region).WorkingArea;
        int x = Math.Clamp(region.Left, area.Left, Math.Max(area.Left, area.Right - Width));
        int y = Math.Clamp(region.Top, area.Top, Math.Max(area.Top, area.Bottom - Height));
        int gap = Px(18);
        Point[] options = [new(x, region.Bottom + gap), new(x, region.Top - Height - gap),
            new(region.Right + gap, y), new(region.Left - Width - gap, y)];
        Location = options.FirstOrDefault(p => area.Contains(new Rectangle(p, Size)), new Point(x, area.Top));
    }

    public void SetRunning(bool running, bool retry = false)
    {
        pause.Text = running ? "暂停" : retry ? "重试" : "继续";
        pause.Selected = !running;
        pause.Invalidate();
        if (!running) Display(new WatchUpdate("已暂停"));
    }

    public void Display(WatchUpdate update)
    {
        status = update.Status;
        failed = update.Failed;
        Invalidate();
        if (update.Text == null) return;
        original = update.Text;
        RenderTranslation();
    }

    void UpdateScrollBar()
    {
        if (!output.IsHandleCreated || output.RecreatingHandle || output.Width < 1) return;
        int lastLine = output.GetLineFromCharIndex(output.TextLength);
        output.ScrollBars = (lastLine + 1) * output.Font.Height > output.Height
            ? ScrollBars.Vertical : ScrollBars.None;
    }
}

// Keep the native selectable text on a separate layer. GDI text drawn
// directly into an extended DWM frame loses its dark strokes.
sealed class LensText : TextBox
{
    [DllImport("user32.dll")]
    static extern bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, int flags);

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80000; // WS_EX_LAYERED, requires Windows compatibility manifest
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetLayeredWindowAttributes(Handle, 0, 212, 2);
        RoundCorners();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (IsHandleCreated) RoundCorners();
    }

    void RoundCorners()
    {
        if (Width < 8 || Height < 8) return;
        using var path = new System.Drawing.Drawing2D.GraphicsPath();
        path.AddRoundedRectangle(ClientRectangle, new Size(8, 8));
        Region = new Region(path);
    }
}
