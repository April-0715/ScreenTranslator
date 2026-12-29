using System.Runtime.InteropServices;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, @"Local\ScreenTranslatorPP5", out bool first);
        ApplicationConfiguration.Initialize();
        if (!first)
        {
            MessageBox.Show("屏译已在托盘运行。按 Ctrl + Alt + S 或双击托盘图标框选。", "屏译");
            return;
        }
        using var app = new TrayApp();
        Application.Run(app);
    }
}

sealed class TrayApp : ApplicationContext
{
    readonly WatchSession session = new();
    readonly NotifyIcon tray;
    readonly ContextMenuStrip menu = new();
    readonly Icon icon = CreateIcon();
    readonly Hotkey hotkey;
    Viewer? viewer;
    Selection? picker;
    Rectangle region;
    bool exiting;

    public TrayApp()
    {
        hotkey = new Hotkey(SelectArea);
        menu.Items.Add("框选区域", null, (_, _) => SelectArea());
        var last = menu.Items.Add("上次区域", null, (_, _) => ShowArea(region));
        var pause = menu.Items.Add("暂停", null, (_, _) => TogglePause());
        var stop = menu.Items.Add("停止监控", null, (_, _) => viewer?.Close());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => ExitThread());
        menu.Opening += (_, _) =>
        {
            last.Enabled = !region.IsEmpty && viewer == null && Screen.AllScreens.Any(s => s.Bounds.Contains(region));
            pause.Enabled = stop.Enabled = viewer != null;
            pause.Text = session.Running ? "暂停" : "继续";
        };
        tray = new NotifyIcon
        {
            Icon = icon, Text = "屏译 · Ctrl + Alt + S", Visible = true, ContextMenuStrip = menu
        };
        tray.DoubleClick += (_, _) => SelectArea();
        tray.ShowBalloonTip(2500, "屏译", hotkey.Registered
            ? "按 Ctrl + Alt + S 框选文字，Esc 取消"
            : "Ctrl + Alt + S 已被占用，双击托盘图标框选", ToolTipIcon.Info);
    }

    void SelectArea()
    {
        if (picker != null || exiting) return;
        bool active = session.Running;
        session.Pause();
        viewer?.Hide();
        using var selection = new Selection();
        picker = selection;
        var result = selection.ShowDialog();
        picker = null;
        if (exiting) return;
        if (result == DialogResult.OK) ShowArea(selection.RegionOnScreen);
        else if (viewer != null)
        {
            viewer.Show();
            if (active) Resume();
        }
    }

    void ShowArea(Rectangle area)
    {
        region = area;
        if (viewer == null)
        {
            viewer = new Viewer(TogglePause, SelectArea);
            viewer.FormClosed += (_, _) => Stop();
        }
        viewer.PlaceNear(region);
        viewer.Show();
        Resume(clear: true);
    }

    void Resume(bool clear = false)
    {
        viewer!.SetRunning(true);
        viewer.Display(new WatchUpdate("识别中…", clear ? "" : null));
        tray.Text = "屏译 · 监控中 · Ctrl + Alt + S";
        session.Start(region, update =>
        {
            if (update.Failed)
            {
                session.Pause();
                viewer.SetRunning(false, retry: true);
                tray.Text = "屏译 · 已暂停";
            }
            viewer.Display(update);
        });
    }

    void TogglePause()
    {
        if (viewer == null || picker != null) return;
        if (!session.Running) { Resume(); return; }
        session.Pause();
        viewer.SetRunning(false);
        tray.Text = "屏译 · 已暂停";
    }

    void Stop()
    {
        _ = session.StopAsync();
        viewer = null;
        tray.Text = "屏译 · Ctrl + Alt + S";
    }

    protected override void ExitThreadCore()
    {
        exiting = true;
        picker?.Close();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            tray.Dispose();
            hotkey.Dispose();
            menu.Dispose();
            icon.Dispose();
            viewer?.Dispose();
            // The worker never waits for a UI callback.
            session.StopAsync().GetAwaiter().GetResult();
        }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr handle);

    static Icon CreateIcon()
    {
        using var bitmap = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Color.FromArgb(14, 119, 104));
        using var font = new Font("Microsoft YaHei UI", 24, FontStyle.Bold, GraphicsUnit.Pixel);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("译", font, Brushes.White, new Rectangle(0, 0, 32, 32), format);
        var handle = bitmap.GetHicon();
        try { return (Icon)Icon.FromHandle(handle).Clone(); }
        finally { DestroyIcon(handle); }
    }
}

sealed class Hotkey : NativeWindow, IDisposable
{
    [DllImport("user32.dll")]
    static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr window, int id);

    readonly Action select;
    public bool Registered { get; }

    public Hotkey(Action select)
    {
        this.select = select;
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) }); // HWND_MESSAGE
        Registered = RegisterHotKey(Handle, 1, 0x4003, (uint)Keys.S); // Ctrl + Alt, no repeat
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312 && m.WParam == 1) select();
        else base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (Registered) UnregisterHotKey(Handle, 1);
        DestroyHandle();
    }
}
