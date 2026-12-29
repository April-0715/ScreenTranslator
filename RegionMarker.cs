using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

[Flags]
enum Grip { Move = 0, Left = 1, Right = 2, Top = 4, Bottom = 8 }

sealed class RegionMarker : Form
{
    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);

    readonly GlassHint hint = new();
    readonly System.Windows.Forms.Timer escapeFallback = new() { Interval = 32 };
    Hotkey? cancelKey;
    Color accent;
    bool paused, locked, hovered, excluded;
    int inset;
    Point anchor;
    Rectangle area, original;
    Grip grip;
    public bool Editing { get; private set; }
    public event Action? EditStarted;
    public event Action<Rectangle>? EditEnded;

    public RegionMarker()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.Black;
        TransparencyKey = Color.Black;
        Opacity = 0.78;
        DoubleBuffered = true;
        escapeFallback.Tick += (_, _) =>
        {
            if ((GetAsyncKeyState((int)Keys.Escape) & 0x8000) != 0) CancelEdit();
        };
    }

    protected override bool ShowWithoutActivation => true;
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        excluded = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)
            && GlassWindow.SetWindowDisplayAffinity(Handle, 0x11);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var style = base.CreateParams;
            style.ExStyle |= 0x08000000 | 0x80; // NOACTIVATE, TOOLWINDOW
            if (locked) style.ExStyle |= 0x20; // WS_EX_TRANSPARENT on the layered window
            return style;
        }
    }

    public void Mark(Rectangle selection, Color color, bool isPaused, bool isLocked = false)
    {
        accent = color;
        paused = isPaused;
        if (locked != isLocked)
        {
            hint.Hide();
            locked = isLocked;
            hovered = false;
            UpdateStyles();
        }
        inset = LogicalToDeviceUnits(locked ? 6 : 10);
        Position(selection);
        if (!Visible) Show();
        Invalidate();
    }

    void Position(Rectangle selection)
    {
        area = selection;
        var bounds = Rectangle.Inflate(area, inset, inset);
        if (!IsHandleCreated) CreateHandle();
        if (excluded)
        {
            var monitor = Screen.FromRectangle(area).Bounds;
            bounds.Intersect(monitor.Contains(area) ? monitor : SystemInformation.VirtualScreen);
        }
        bool rebuild = bounds.Size != Size || Region == null;
        Bounds = bounds;
        if (!rebuild) return;
        // A real hole lets clicks reach any application, including windows on other threads.
        using var ring = new Region(ClientRectangle);
        ring.Exclude(Rectangle.Inflate(ClientRectangle, -inset, -inset));
        Region = ring.Clone();
    }

    Rectangle Rail => Rectangle.Inflate(ClientRectangle, -inset / 2, -inset / 2);

    IEnumerable<(Grip Grip, Point Center)> Handles()
    {
        var r = Rail;
        int x = r.Left + r.Width / 2, y = r.Top + r.Height / 2;
        yield return (Grip.Left | Grip.Top, new(r.Left, r.Top));
        yield return (Grip.Right | Grip.Top, new(r.Right, r.Top));
        yield return (Grip.Left | Grip.Bottom, new(r.Left, r.Bottom));
        yield return (Grip.Right | Grip.Bottom, new(r.Right, r.Bottom));
        yield return (Grip.Left, new(r.Left, y));
        yield return (Grip.Right, new(r.Right, y));
        yield return (Grip.Top, new(x, r.Top));
        yield return (Grip.Bottom, new(x, r.Bottom));
    }

    Grip Hit(Point p)
    {
        int dx = Math.Min(inset + 2, Rail.Width / 6);
        int dy = Math.Min(inset + 2, Rail.Height / 6);
        foreach (var handle in Handles())
            if (Math.Abs(p.X - handle.Center.X) <= dx && Math.Abs(p.Y - handle.Center.Y) <= dy)
                return handle.Grip;
        return Grip.Move;
    }

    static Cursor CursorFor(Grip target) => target switch
    {
        Grip.Top or Grip.Bottom => Cursors.SizeNS,
        Grip.Left or Grip.Right => Cursors.SizeWE,
        (Grip.Left | Grip.Top) or (Grip.Right | Grip.Bottom) => Cursors.SizeNWSE,
        Grip.Move => Cursors.SizeAll,
        _ => Cursors.SizeNESW
    };

    // Always compute from the mouse-down snapshot in physical screen pixels.
    internal static Rectangle Adjust(Rectangle start, Grip handle, int dx, int dy, Rectangle desktop)
    {
        if (handle == Grip.Move)
        {
            int x = Math.Clamp(start.X + dx, desktop.Left, desktop.Right - start.Width);
            int y = Math.Clamp(start.Y + dy, desktop.Top, desktop.Bottom - start.Height);
            return new Rectangle(x, y, start.Width, start.Height);
        }
        int left = start.Left, right = start.Right, top = start.Top, bottom = start.Bottom;
        if (handle.HasFlag(Grip.Left)) left = Math.Clamp(left + dx, desktop.Left, right - 16);
        if (handle.HasFlag(Grip.Right)) right = Math.Clamp(right + dx, left + 16, desktop.Right);
        if (handle.HasFlag(Grip.Top)) top = Math.Clamp(top + dy, desktop.Top, bottom - 12);
        if (handle.HasFlag(Grip.Bottom)) bottom = Math.Clamp(bottom + dy, top + 12, desktop.Bottom);
        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (locked || Editing || e.Button != MouseButtons.Left) return;
        anchor = PointToScreen(e.Location);
        original = area;
        grip = Hit(e.Location);
        Editing = true;
        Capture = true;
        // The marker never activates. Reserve Esc only while dragging so that
        // cancelling an edit does not also dismiss the underlying application.
        cancelKey = new Hotkey(CancelEdit);
        if (!cancelKey.Bind(Keys.Escape)) escapeFallback.Start();
        EditStarted?.Invoke();
        DragTo(anchor);
    }

    void DragTo(Point screen)
    {
        var next = Adjust(original, grip, screen.X - anchor.X, screen.Y - anchor.Y, SystemInformation.VirtualScreen);
        if (next != area) Position(next);
        hint.Present($"{area.Width} × {area.Height}   ·   Esc 取消", screen);
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (locked) return;
        if (Editing) DragTo(PointToScreen(e.Location));
        else
        {
            var target = Hit(e.Location);
            if (hovered && grip == target) return;
            hovered = true;
            grip = target;
            Invalidate();
        }
        Cursor = CursorFor(grip);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!Editing) hint.Hide();
        hovered = false;
        Invalidate();
    }

    protected override void OnMouseHover(EventArgs e)
    {
        base.OnMouseHover(e);
        if (!locked && !Editing)
            hint.Present("拖动边框移动  ·  拖动圆点缩放", Cursor.Position, 1800);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        if (!Visible)
        {
            hovered = false;
            hint.Hide();
        }
        base.OnVisibleChanged(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (Editing && e.Button == MouseButtons.Left)
        {
            DragTo(PointToScreen(e.Location));
            Finish(area);
        }
        base.OnMouseUp(e);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (Editing && !Capture) CancelEdit();
    }

    public void CancelEdit()
    {
        if (Editing) Finish(original);
    }

    void Finish(Rectangle result)
    {
        Editing = false;
        cancelKey?.Dispose();
        cancelKey = null;
        escapeFallback.Stop();
        Capture = false;
        hint.Hide();
        if (!Screen.AllScreens.Any(s => s.Bounds.IntersectsWith(result))) result = original;
        Position(result);
        var pointer = PointToClient(Cursor.Position);
        hovered = Region?.IsVisible(pointer) == true;
        if (hovered)
        {
            grip = Hit(pointer);
            Cursor = CursorFor(grip);
        }
        Invalidate();
        EditEnded?.Invoke(result);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = Rail;
        int radius = Math.Min(inset * 2, Math.Min(rect.Width, rect.Height) / 2);
        using var path = new GraphicsPath();
        path.AddRoundedRectangle(rect, new Size(radius, radius));
        bool active = !locked && (hovered || Editing);
        using var rim = new Pen(Color.FromArgb(34, 71, 76), active ? inset - 1 : locked ? 4 : inset - 3);
        using var light = new LinearGradientBrush(rect, Color.White, Color.FromArgb(99, 156, 161), 73f);
        using var glass = new Pen(light, active ? inset - 3 : locked ? 3 : inset - 5);
        using var stroke = new Pen(accent, Editing ? 3 : 2);
        if (paused && !Editing) stroke.DashStyle = DashStyle.Dash;
        g.DrawPath(rim, path);
        g.DrawPath(glass, path);
        g.DrawPath(stroke, path);
        if (!active) return;
        foreach (var handle in Handles())
        {
            int d = handle.Grip == grip ? inset : inset - 2;
            var dot = new Rectangle(handle.Center.X - d / 2, handle.Center.Y - d / 2, d, d);
            using var body = new SolidBrush(handle.Grip == grip ? accent : Color.White);
            g.FillEllipse(body, dot);
            g.DrawEllipse(Pens.DarkSlateGray, dot);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Editing = false;
            cancelKey?.Dispose();
            cancelKey = null;
            escapeFallback.Dispose();
            hint.Dispose();
        }
        base.Dispose(disposing);
    }
}
