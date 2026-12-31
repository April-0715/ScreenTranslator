sealed class SettingsWindow : GlassWindow
{
    readonly TrayApp app;
    readonly GlassButton marker, pin, layout, shortcut, smaller, bigger, regionLock, glossary, context;
    readonly List<GlassButton> colors = new(), align = new(), speeds = new();
    readonly Font heading = new("Microsoft YaHei UI", 15, FontStyle.Bold);
    readonly Font small = new("Microsoft YaHei UI", 9);
    bool recording;
    string? warning;

    public SettingsWindow(TrayApp app)
    {
        this.app = app;
        Text = "屏译设置";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(430, 636);
        AddButton("关闭", new(372, 16, 34, 34), Close, "\uE711");
        marker = AddSwitch("显示选区标记", 95, () => app.Change(app.Options with { Marker = !app.Options.Marker }));
        string[] names = ["薄荷绿", "紫罗兰", "杏橙色"];
        for (int i = 0; i < Palette.Length; i++)
        {
            int index = i;
            var button = new GlassButton
            {
                Text = names[i], AccessibleName = names[i], Swatch = Palette[i],
                Bounds = new Rectangle(298 + 39 * i, 135, 30, 30)
            };
            button.Click += (_, _) => app.Change(app.Options with { Accent = index });
            colors.Add(button);
            Controls.Add(button);
        }
        regionLock = AddSwitch("锁定选区", 177, app.ToggleLock);
        shortcut = AddButton("", new(202, 213, 204, 35), () =>
        {
            recording = !recording;
            RefreshValues();
        });
        shortcut.AccessibleName = "设置框选热键";
        shortcut.LostFocus += (_, _) => FinishRecording();
        smaller = AddButton("减小字号", new(270, 296, 34, 32),
            () => app.Change(app.Options with { FontSize = app.Options.FontSize - 1 }), "\uE738");
        bigger = AddButton("增大字号", new(372, 296, 34, 32),
            () => app.Change(app.Options with { FontSize = app.Options.FontSize + 1 }), "\uE710");
        align.Add(AddButton("左对齐", new(236, 338, 82, 32), () => app.Change(app.Options with { Centered = false })));
        align.Add(AddButton("居中", new(324, 338, 82, 32), () => app.Change(app.Options with { Centered = true })));
        layout = AddSwitch("智能排版", 385, () => app.Change(app.Options with { SmartLayout = !app.Options.SmartLayout }));
        pin = AddSwitch("译文窗口置顶", 433, () => app.Change(app.Options with { Pinned = !app.Options.Pinned }));
        glossary = AddSwitch("动态术语表", 497, () => app.Change(app.Options with { Glossary = !app.Options.Glossary }));
        glossary.Left = 150;
        context = AddSwitch("上下文记忆", 497, () => app.Change(app.Options with { ContextMemory = !app.Options.ContextMemory }));
        string[] modes = ["省电", "均衡", "流畅"];
        for (int i = 0; i < modes.Length; i++)
        {
            int index = i;
            speeds.Add(AddButton(modes[i], new(190 + i * 74, 547, 68, 33),
                () => app.Change(app.Options with { Speed = index })));
        }
        AddButton("恢复默认", new(24, 588, 96, 32), () => app.Change(new Preferences()));
        AddButton("完成", new(326, 588, 80, 32), Close).Selected = true;
        RefreshValues();
    }

    GlassButton AddSwitch(string name, int y, Action click)
    {
        var button = new GlassButton { Text = name, AccessibleName = name, IsSwitch = true, Bounds = new(360, y, 46, 26) };
        button.Click += (_, _) => click();
        Controls.Add(button);
        return button;
    }

    public bool FinishRecording()
    {
        if (!recording) return false;
        recording = false;
        RefreshValues();
        return true;
    }

    public void Warn(string message)
    {
        RefreshValues();
        warning = message;
        Invalidate();
    }

    public void RefreshValues()
    {
        var p = app.Options;
        warning = app.ShortcutActive ? null : "当前热键已被占用";
        regionLock.Selected = p.Locked;
        marker.Selected = p.Marker;
        pin.Selected = p.Pinned;
        layout.Selected = p.SmartLayout;
        glossary.Selected = p.Glossary;
        context.Selected = p.ContextMemory;
        smaller.Enabled = p.FontSize > 10;
        bigger.Enabled = p.FontSize < 24;
        for (int i = 0; i < colors.Count; i++) colors[i].Selected = p.Accent == i;
        for (int i = 0; i < speeds.Count; i++) speeds[i].Selected = p.Speed == i;
        align[0].Selected = !p.Centered;
        align[1].Selected = p.Centered;
        shortcut.Selected = recording;
        shortcut.Text = recording ? "按下新组合键…" : Hotkey.Name(p.Shortcut);
        Invalidate(true);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            if (!FinishRecording()) Close();
            return true;
        }
        if (!recording) return base.ProcessCmdKey(ref msg, keyData);
        if (keyData == (Keys.Alt | Keys.F4)) return base.ProcessCmdKey(ref msg, keyData);
        if (Hotkey.Valid(keyData))
        {
            recording = false;
            app.Change(app.Options with { Shortcut = keyData });
        }
        else if ((keyData & Keys.KeyCode) is not (Keys.ControlKey or Keys.ShiftKey or Keys.Menu))
            Warn("需包含 Ctrl 或 Alt 和字母等");
        return true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        DrawText(g, "屏译设置", heading, ForeColor, 22, 13, 260, 40);
        void Section(string text, int y)
        {
            DrawText(g, text, small, Mint, 22, y, 100, 22);
            using var line = new Pen(Color.FromArgb(55, Color.White));
            int start = Px(32) + TextRenderer.MeasureText(text, small).Width;
            g.DrawLine(line, start, Px(y + 11), Px(405), Px(y + 11));
        }
        void Label(string text, int y) => DrawText(g, text, Font, ForeColor, 22, y, 172, 26);
        Section("选区与快捷键", 62);
        Label("显示选区标记", 95);
        Label("标记颜色", 137);
        Label("锁定选区", 177);
        DrawText(g, "锁定后可点击边框下方内容", small, Muted, 106, 177, 236, 26);
        Label("框选热键", 217);
        Section("译文显示", 261);
        Label("文字大小", 299);
        DrawText(g, $"{app.Options.FontSize} pt", Font, ForeColor, 318, 299, 56, 26);
        Label("对齐方式", 341);
        Label("智能排版", 376);
        DrawText(g, "清理多余空格，长段落按句分行", small, Muted, 22, 399, 316, 20);
        Label("译文窗口置顶", 433);
        Section("翻译与性能", 467);
        DrawText(g, "动态术语表", Font, ForeColor, 22, 497, 126, 26);
        DrawText(g, "上下文记忆", Font, ForeColor, 232, 497, 126, 26);
        DrawText(g, "开启或关闭上下文记忆都会清空上下文缓存", small, Muted, 22, 523, 384, 21);
        Label("采样速度", 550);
        if (warning != null) DrawText(g, warning, small, Color.Salmon, 121, 589, 204, 30);
        else DrawText(g, "更改自动保存", small, Muted, 185, 589, 140, 30);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { heading.Dispose(); small.Dispose(); }
        base.Dispose(disposing);
    }
}

sealed class TrayMenu : GlassWindow
{
    public TrayMenu(TrayApp app)
    {
        Text = "屏译菜单";
        int y = 10;
        void Item(string label, Action action)
        {
            AddButton(label, new(10, y, 210, 35), () => { Close(); action(); });
            y += 39;
        }
        Item("框选区域   " + Hotkey.Name(app.Options.Shortcut), app.SelectArea);
        if (app.CanRestore) Item("上次区域", app.Restore);
        if (app.Watching)
        {
            Item(app.Running ? "暂停" : "继续", app.TogglePause);
            if (app.Options.Marker) Item(app.Options.Locked ? "解锁选区" : "锁定选区", app.ToggleLock);
            Item("停止监控", app.StopWatching);
        }
        Item("设置", app.ShowSettings);
        Item("退出", app.ExitThread);
        ClientSize = new Size(230, y + 6);
        Deactivate += (_, _) => { if (Visible && !Disposing) BeginInvoke(Close); };
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    public void OpenAt(Point cursor)
    {
        var area = Screen.FromPoint(cursor).WorkingArea;
        Location = new Point(Math.Clamp(cursor.X - Width / 2, area.Left, area.Right - Width),
            Math.Clamp(cursor.Y - Height - 6, area.Top, area.Bottom - Height));
        Show();
        Activate();
    }
}
