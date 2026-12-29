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
            MessageBox.Show("屏译已在运行，双击托盘图标即可框选。", "屏译");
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
    readonly RegionMarker marker = new();
    SettingsWindow? settings;
    TrayMenu? menu;
    readonly Icon icon = CreateIcon();
    readonly Hotkey hotkey;
    Viewer? viewer;
    Selection? picker;
    Rectangle region;
    bool exiting, resumeAfterEdit;
    public Preferences Options { get; private set; } = Preferences.Load();
    public bool Running => session.Running;
    public bool Watching => viewer != null;
    public bool CanRestore => !Watching && !region.IsEmpty && SystemInformation.VirtualScreen.Contains(region);
    public bool ShortcutActive => hotkey.Registered;

    public TrayApp()
    {
        LensPaint.Configure(Options);
        marker.EditStarted += () =>
        {
            resumeAfterEdit = Running;
            session.Pause();
            viewer?.Display(new WatchUpdate("调整选区…"));
        };
        marker.EditEnded += FinishEdit;
        hotkey = new Hotkey(() =>
        {
            if (settings?.FinishRecording() != true) SelectArea();
        });
        hotkey.Bind(Options.Shortcut);
        session.Speed = Options.Speed;
        tray = new NotifyIcon
        {
            Icon = icon, Text = "屏译 · " + Hotkey.Name(Options.Shortcut), Visible = true
        };
        tray.MouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Right || picker != null) return;
            menu?.Close();
            menu = new TrayMenu(this);
            menu.FormClosed += (_, _) => menu = null;
            menu.OpenAt(Cursor.Position);
        };
        tray.DoubleClick += (_, _) => SelectArea();
        tray.ShowBalloonTip(2500, "屏译", hotkey.Registered
            ? $"按 {Hotkey.Name(Options.Shortcut)} 框选文字，Esc 取消"
            : "快捷键已被占用，请在设置里更换", ToolTipIcon.Info);
    }

    public void ShowSettings()
    {
        if (settings == null)
        {
            settings = new SettingsWindow(this);
            settings.FormClosed += (_, _) => settings = null;
            if (viewer != null)
            {
                var work = Screen.FromControl(viewer).WorkingArea;
                int x = viewer.Right + 12 + settings.Width <= work.Right
                    ? viewer.Right + 12 : viewer.Left - settings.Width - 12;
                if (x >= work.Left && work.Height >= settings.Height)
                {
                    settings.StartPosition = FormStartPosition.Manual;
                    settings.Location = new Point(x, Math.Clamp(viewer.Top, work.Top, work.Bottom - settings.Height));
                }
            }
            settings.Show();
        }
        settings.Activate();
    }

    public void Change(Preferences next)
    {
        if (!hotkey.Bind(next.Shortcut) && next.Shortcut != Options.Shortcut)
        {
            settings?.Warn("快捷键已被占用，请换一个组合");
            return;
        }
        marker.CancelEdit();
        Options = next;
        LensPaint.Configure(Options);
        session.Speed = Options.Speed;
        settings?.RefreshValues();
        viewer?.ApplyPreferences();
        UpdateMarker();
        try { Options.Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (settings != null) settings.Warn("无法保存，本次运行仍然生效");
            else tray.ShowBalloonTip(2000, "屏译", "无法写入本地设置", ToolTipIcon.Warning);
        }
    }

    void FinishEdit(Rectangle next)
    {
        if (viewer == null || exiting) return;
        bool changed = next != region;
        region = next;
        if (changed && viewer.Bounds.IntersectsWith(region)) viewer.PlaceNear(region);
        if (resumeAfterEdit) Resume(clear: changed);
        else
        {
            viewer.Display(new WatchUpdate("已暂停"));
            UpdateMarker();
        }
    }

    public void ToggleLock() => Change(Options with { Locked = !Options.Locked });

    void UpdateMarker()
    {
        if (Watching && picker == null && Options.Marker)
            marker.Mark(region, GlassWindow.Palette[Options.Accent], !Running, Options.Locked);
        else marker.Hide();
        tray.Text = $"屏译 · {(Watching ? Running ? "监控中" : "已暂停" : "待机")} · {Hotkey.Name(Options.Shortcut)}";
    }

    public void Restore() => ShowArea(region);
    public void StopWatching() => viewer?.Close();

    public void SelectArea()
    {
        if (picker != null || exiting) return;
        marker.CancelEdit();
        bool active = session.Running;
        menu?.Close();
        settings?.Close();
        session.Pause();
        marker.Hide();
        viewer?.Hide();
        using var selection = new Selection(GlassWindow.Palette[Options.Accent]);
        picker = selection;
        var result = selection.ShowDialog();
        picker = null;
        if (exiting) return;
        if (result == DialogResult.OK) ShowArea(selection.RegionOnScreen);
        else if (viewer != null)
        {
            viewer.Show();
            if (active) Resume();
            else UpdateMarker();
        }
    }

    void ShowArea(Rectangle area)
    {
        region = area;
        if (viewer == null)
        {
            viewer = new Viewer(this);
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
        session.Start(region, update =>
        {
            if (update.Failed)
            {
                session.Pause();
                viewer.SetRunning(false, retry: true);
                UpdateMarker();
            }
            viewer.Display(update);
        });
        UpdateMarker();
    }

    public void TogglePause()
    {
        if (viewer == null || picker != null || marker.Editing) return;
        if (!session.Running) { Resume(); return; }
        session.Pause();
        viewer.SetRunning(false);
        UpdateMarker();
    }

    void Stop()
    {
        viewer = null;
        marker.CancelEdit();
        _ = session.StopAsync();
        UpdateMarker();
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
            menu?.Dispose();
            settings?.Dispose();
            marker.Dispose();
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
    int registeredId;
    Keys current;
    public bool Registered => registeredId != 0;

    public static bool Valid(Keys keys)
    {
        var key = keys & Keys.KeyCode;
        return (keys & (Keys.Control | Keys.Alt)) != 0 &&
            key is >= Keys.A and <= Keys.Z or >= Keys.D0 and <= Keys.D9 or >= Keys.F1 and <= Keys.F12;
    }

    public static string Name(Keys keys) => new KeysConverter().ConvertToString(keys)!.Replace("+", " + ");

    public bool Bind(Keys keys)
    {
        if (Registered && keys == current) return true;
        int next = registeredId == 1 ? 2 : 1;
        uint modifiers = 0x4000; // MOD_NOREPEAT
        if (keys.HasFlag(Keys.Control)) modifiers |= 2;
        if (keys.HasFlag(Keys.Alt)) modifiers |= 1;
        if (keys.HasFlag(Keys.Shift)) modifiers |= 4;
        if (!RegisterHotKey(Handle, next, modifiers, (uint)(keys & Keys.KeyCode))) return false;
        if (Registered) UnregisterHotKey(Handle, registeredId);
        current = keys;
        registeredId = next;
        return true;
    }

    public Hotkey(Action select)
    {
        this.select = select;
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) }); // HWND_MESSAGE
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312 && Registered && m.WParam == registeredId) select();
        else base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (Registered) UnregisterHotKey(Handle, registeredId);
        DestroyHandle();
    }
}
