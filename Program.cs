using System.Runtime.InteropServices;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, @"Local\ScreenTranslatorPP5", out bool first);
        if (!first) { MessageBox.Show("屏译已在托盘运行。按 Ctrl + Alt + S 框选。"); return; }
        ApplicationConfiguration.Initialize();
        using var window = new Viewer();
        Application.Run();
    }
}

sealed class Viewer : Form
{
    [DllImport("user32.dll")]
    static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")]
    static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

    readonly NotifyIcon tray;
    readonly TextBox output = new()
    {
        Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None,
        ScrollBars = ScrollBars.Vertical, BackColor = Color.White, ForeColor = Color.FromArgb(24, 38, 55),
        Font = new Font("Microsoft YaHei UI", 13)
    };
    readonly Button pause = new() { Text = "暂停", AutoSize = true, FlatStyle = FlatStyle.System };
    readonly System.Windows.Forms.Timer timer = new() { Interval = 250 };
    Rectangle region;
    bool selecting, busy, exiting;
    byte[]? previous;
    string? source;
    CancellationTokenSource? monitoring, request;
    Task<Ocr>? model;
    Translator? translator;

    public Viewer()
    {
        Text = "屏译";
        FormBorderStyle = FormBorderStyle.SizableToolWindow;
        TopMost = true;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.White;
        Padding = new Padding(12);
        ClientSize = new Size(430, 152);
        MinimumSize = new Size(280, 150);
        var controls = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        var pick = new Button { Text = "重选区域", AutoSize = true, FlatStyle = FlatStyle.System };
        pick.Click += (_, _) => SelectArea();
        pause.Click += (_, _) => { if (monitoring == null) ResumeWatch(); else PauseWatch(); };
        controls.Controls.AddRange([pick, pause]);
        Controls.Add(output);
        Controls.Add(controls);
        var menu = new ContextMenuStrip();
        menu.Items.Add("框选区域    Ctrl + Alt + S", null, (_, _) => SelectArea());
        menu.Items.Add("停止监控", null, (_, _) => StopWatch());
        menu.Items.Add("退出", null, (_, _) => { exiting = true; StopWatch(); Application.ExitThread(); });
        tray = new NotifyIcon
        {
            Icon = SystemIcons.Information, Text = "屏译 · Ctrl + Alt + S", Visible = true, ContextMenuStrip = menu
        };
        tray.DoubleClick += (_, _) => SelectArea();
        timer.Tick += (_, _) => Sample();
        bool registered = RegisterHotKey(Handle, 1, 0x4003, (uint)Keys.S);
        SetWindowDisplayAffinity(Handle, 0x11);
        tray.ShowBalloonTip(3000, "屏译", registered ? "按 Ctrl + Alt + S 框选翻译区域" : "热键被占用，双击托盘图标框选", ToolTipIcon.Info);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312) { BeginInvoke(SelectArea); return; }
        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            StopWatch();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (IsHandleCreated) UnregisterHotKey(Handle, 1);
            StopWatch();
            tray.Dispose();
            timer.Dispose();
        }
        base.Dispose(disposing);
    }

    void SelectArea()
    {
        if (selecting) return;
        selecting = true;
        bool active = monitoring != null;
        PauseWatch();
        Hide();
        using var picker = new Selection();
        bool selected = picker.ShowDialog() == DialogResult.OK;
        selecting = false;
        if (selected)
        {
            region = picker.RegionOnScreen;
            var area = Screen.FromRectangle(region).WorkingArea;
            int x = Math.Clamp(region.Left, area.Left, Math.Max(area.Left, area.Right - Width));
            int y = Math.Clamp(region.Top, area.Top, Math.Max(area.Top, area.Bottom - Height));
            Point[] options = [new(x, region.Bottom + 10), new(x, region.Top - Height - 10),
                new(region.Right + 10, y), new(region.Left - Width - 10, y)];
            Location = options.FirstOrDefault(p => area.Contains(new Rectangle(p, Size)), area.Location);
        }
        if (region.IsEmpty) return;
        Show();
        if (selected || active) ResumeWatch();
    }

    void PauseWatch()
    {
        timer.Stop();
        monitoring?.Cancel();
        monitoring?.Dispose();
        monitoring = null;
        request?.Cancel();
        pause.Text = "继续";
        Text = "屏译 · 已暂停";
    }

    void StopWatch()
    {
        PauseWatch();
        region = Rectangle.Empty;
        Hide();
        translator?.Dispose();
        translator = null;
        var old = model;
        model = null;
        if (old != null) _ = ReleaseAfterRead(old, currentRead);
    }

    Task currentRead = Task.CompletedTask;
    static async Task ReleaseAfterRead(Task<Ocr> old, Task read)
    {
        try { await read.ConfigureAwait(false); }
        catch (Exception) { /* The sampling loop reports failures. */ }
        if (old.IsCompletedSuccessfully) old.Result.Dispose();
    }

    void ResumeWatch()
    {
        monitoring = new();
        previous = null;
        source = null;
        pause.Text = "暂停";
        Text = "屏译";
        output.Text = "正在识别…";
        timer.Start();
        Sample();
    }

    static bool Changed(byte[] a, byte[] b)
    {
        int changes = 0;
        for (int i = 0; i < a.Length; i += 4)
        {
            int delta = a[i] - b[i] + 2 * (a[i + 1] - b[i + 1]) + a[i + 2] - b[i + 2];
            if (Math.Abs(delta) > 32 && ++changes >= 3) return true;
        }
        return false;
    }

    async void Sample()
    {
        if (busy || monitoring == null) return;
        busy = true;
        var token = monitoring.Token;
        try
        {
            using var frame = new Bitmap(region.Width, region.Height);
            using (var g = Graphics.FromImage(frame))
                g.CopyFromScreen(region.Location, Point.Empty, region.Size);
            var pixels = Ocr.Pixels(frame, new Rectangle(Point.Empty, region.Size),
                Math.Min(400, frame.Width), Math.Min(120, frame.Height));
            if (previous != null && !Changed(pixels, previous)) return;
            previous = pixels;
            model ??= Task.Run(() => new Ocr());
            var loaded = model;
            var read = Task.Run(async () => (await loaded).Read(frame, token), token);
            currentRead = read;
            string line = await read;
            if (token.IsCancellationRequested || source == line) return;
            source = line;
            request?.Cancel();
            if (line.Length == 0) { output.Clear(); return; }
            Translate(line);
        }
        catch (Exception ex)
        {
            if (model?.IsFaulted == true) model = null;
            if (!token.IsCancellationRequested) Fail(ex);
        }
        finally { busy = false; }
    }

    async void Translate(string line)
    {
        using var pending = new CancellationTokenSource();
        request = pending;
        output.Text = "正在翻译…";
        try
        {
            translator ??= new Translator();
            string text = await translator.Translate(line, pending.Token);
            if (!pending.IsCancellationRequested) output.Text = text;
        }
        catch (Exception ex)
        {
            if (!pending.IsCancellationRequested) Fail(ex);
        }
        finally { if (request == pending) request = null; }
    }

    void Fail(Exception ex)
    {
        Console.Error.WriteLine(ex);
        PauseWatch();
        output.Text = ex.Message;
    }
}
