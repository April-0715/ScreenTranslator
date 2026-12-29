using System.Runtime.InteropServices;

sealed class Viewer : Form
{
    [DllImport("user32.dll")]
    static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    static readonly Color Surface = Color.FromArgb(28, 33, 42);
    static readonly Color Mint = Color.FromArgb(125, 230, 199);
    static readonly Color Muted = Color.FromArgb(174, 188, 205);
    readonly TextBox output = new()
    {
        Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None,
        BackColor = Surface, ForeColor = Color.WhiteSmoke, HideSelection = false,
        Font = new Font("Microsoft YaHei UI", 13), AccessibleName = "译文"
    };
    readonly Label status = new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true,
        ForeColor = Mint, Margin = Padding.Empty
    };
    readonly Button pause;
    readonly ToolTip tips = new();

    protected override bool ShowWithoutActivation => true;

    public Viewer(Action toggle, Action pick)
    {
        Text = "屏译";
        FormBorderStyle = FormBorderStyle.SizableToolWindow;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Surface;
        ForeColor = Color.WhiteSmoke;
        Font = new Font("Microsoft YaHei UI", 9);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        Padding = new Padding(14, 10, 14, 12);
        ClientSize = new Size(420, 132);
        MinimumSize = new Size(340, 150);

        var bar = new TableLayoutPanel
        {
            ColumnCount = 3, RowCount = 1, Dock = DockStyle.Bottom, Height = 44,
            Padding = new Padding(0, 12, 0, 0)
        };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 94));
        pause = MakeButton("暂停", toggle);
        bar.Paint += (_, e) =>
        {
            using var line = new Pen(Color.FromArgb(50, 59, 71));
            e.Graphics.DrawLine(line, 0, 0, bar.Width, 0);
        };
        status.Padding = new Padding(16, 0, 0, 0);
        status.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(status.ForeColor);
            int size = LogicalToDeviceUnits(7);
            e.Graphics.FillEllipse(brush, 2, (status.Height - size) / 2, size, size);
        };
        bar.Controls.Add(status, 0, 0);
        bar.Controls.Add(pause, 1, 0);
        bar.Controls.Add(MakeButton("重选区域", pick), 2, 0);
        Controls.Add(output);
        Controls.Add(bar);
        tips.SetToolTip(output, "Ctrl + C 复制选中内容，未选中时复制全文。Ctrl + 滚轮调整字号。");
        output.MouseWheel += (_, e) =>
        {
            if (ModifierKeys != Keys.Control) return;
            if (e is HandledMouseEventArgs wheel) wheel.Handled = true;
            int size = Math.Clamp((int)output.Font.Size + Math.Sign(e.Delta), 10, 24);
            var old = output.Font;
            output.Font = new Font(old.FontFamily, size);
            old.Dispose();
            UpdateScrollBar();
        };
        output.Resize += (_, _) => UpdateScrollBar();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != (Keys.Control | Keys.C) || output.TextLength == 0)
            return base.ProcessCmdKey(ref msg, keyData);
        try
        {
            Clipboard.SetText(output.SelectionLength > 0 ? output.SelectedText : output.Text);
            tips.Show("已复制", output, 4, 4, 900);
        }
        catch (ExternalException) { tips.Show("剪贴板正忙，请重试", output, 4, 4, 1200); }
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) tips.Dispose();
        base.Dispose(disposing);
    }

    static Button MakeButton(string text, Action action)
    {
        var button = new Button
        {
            Text = text, Dock = DockStyle.Fill, Margin = new Padding(8, 0, 0, 0),
            FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(49, 57, 71),
            ForeColor = Color.WhiteSmoke, Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += (_, _) => action();
        return button;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1, color = ColorTranslator.ToWin32(Surface);
        DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        DwmSetWindowAttribute(Handle, 35, ref color, sizeof(int));
        SetWindowDisplayAffinity(Handle, 0x11); // WDA_EXCLUDEFROMCAPTURE
    }

    public void PlaceNear(Rectangle region)
    {
        var area = Screen.FromRectangle(region).WorkingArea;
        int x = Math.Clamp(region.Left, area.Left, Math.Max(area.Left, area.Right - Width));
        int y = Math.Clamp(region.Top, area.Top, Math.Max(area.Top, area.Bottom - Height));
        Point[] options = [new(x, region.Bottom + 10), new(x, region.Top - Height - 10),
            new(region.Right + 10, y), new(region.Left - Width - 10, y)];
        Location = options.FirstOrDefault(p => area.Contains(new Rectangle(p, Size)), new Point(x, area.Top));
    }

    public void SetRunning(bool running, bool retry = false)
    {
        pause.Text = running ? "暂停" : retry ? "重试" : "继续";
        pause.BackColor = running ? Color.FromArgb(49, 57, 71) : Mint;
        pause.ForeColor = running ? Color.WhiteSmoke : Surface;
        pause.FlatAppearance.MouseOverBackColor = running ? Color.FromArgb(62, 77, 94) : Color.FromArgb(171, 244, 220);
        if (!running) Display(new WatchUpdate("已暂停"));
    }

    public void Display(WatchUpdate update)
    {
        status.ForeColor = update.Failed ? Color.Salmon : update.Status == "监控中" ? Mint : Muted;
        status.Text = update.Status;
        if (update.Text == null || update.Text == output.Text) return;
        output.Text = update.Text;
        output.SelectionStart = 0;
        UpdateScrollBar();
    }

    void UpdateScrollBar()
    {
        if (!output.IsHandleCreated || output.Width < 1) return;
        int lastLine = output.GetLineFromCharIndex(output.TextLength);
        output.ScrollBars = (lastLine + 1) * output.Font.Height > output.Height
            ? ScrollBars.Vertical : ScrollBars.None;
    }
}
