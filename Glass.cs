using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

class GlassWindow : Form
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")]
    static extern int DwmExtendFrameIntoClientArea(IntPtr window, int[] margins);
    [DllImport("user32.dll")]
    internal static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
    [DllImport("user32.dll")]
    static extern bool SetWindowCompositionAttribute(IntPtr window, ref CompositionData data);

    [StructLayout(LayoutKind.Sequential)]
    struct CompositionData
    {
        public int Attribute;
        public IntPtr Policy;
        public int Size;
    }

    internal static readonly Color Mint = LensPaint.Jade;
    internal static readonly Color Muted = Color.FromArgb(66, 95, 94);
    internal static readonly Color[] Palette = [Color.FromArgb(92, 234, 195), Color.FromArgb(177, 161, 255), Color.FromArgb(255, 183, 115)];
    internal bool Excluded { get; private set; }
    readonly LensPatch patch = new();
    readonly System.Windows.Forms.Timer rest = new() { Interval = 175 };
    Point? highlight;
    Rectangle patchBounds;
    bool moving;
    protected bool Resizable { get; init; }
    protected int Px(int value) => LogicalToDeviceUnits(value);

    protected GlassWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        BackColor = Color.Black;
        ForeColor = LensPaint.Ink;
        rest.Tick += (_, _) =>
        {
            rest.Stop();
            patch.Dispose();
            highlight = null;
            Invalidate();
        };
        Font = new Font("Microsoft YaHei UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Excluded = SetWindowDisplayAffinity(Handle, 0x11) && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);
        int dark = 0, rounded = 2;
        DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        DwmSetWindowAttribute(Handle, 33, ref rounded, sizeof(int));
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17134) || SystemInformation.HighContrast)
        {
            BackColor = Color.FromArgb(229, 241, 240);
            return;
        }

        // Keep the client background transparent to the compositor. Windows supplies the blur.
        DwmExtendFrameIntoClientArea(Handle, [-1, -1, -1, -1]);
        int acrylic = 3;
        DwmSetWindowAttribute(Handle, 38, ref acrylic, sizeof(int));
        int[] policy = [4, 2, unchecked((int)0x91eff6f1), 0]; // Acrylic, tint in ABGR
        var data = new CompositionData { Attribute = 19, Size = policy.Length * sizeof(int) };
        data.Policy = Marshal.AllocHGlobal(data.Size);
        try
        {
            Marshal.Copy(policy, 0, data.Policy, policy.Length);
            if (!SetWindowCompositionAttribute(Handle, ref data)) BackColor = Color.FromArgb(229, 241, 240);
        }
        catch (EntryPointNotFoundException) { BackColor = Color.FromArgb(229, 241, 240); }
        finally { Marshal.FreeHGlobal(data.Policy); }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        var g = e.Graphics;
        var rect = Rectangle.Inflate(ClientRectangle, -1, -1);
        if (rect.Width < 4 || rect.Height < 4) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int radius = Math.Min(Px(17), rect.Height / 2);
        using var path = new GraphicsPath();
        path.AddRoundedRectangle(rect, new Size(radius, radius));
        using var tint = new LinearGradientBrush(rect, Color.FromArgb(120, 255, 255, 255),
            Color.FromArgb(45, 215, 240, 236), 65f);
        using var curve = new Pen(tint, 5f);
        g.DrawPath(curve, path);
        if (patch.Image is { } lens)
        {
            var state = g.Save();
            g.SetClip(path, CombineMode.Intersect);
            g.DrawImageUnscaled(lens, patchBounds.Location);
            g.Restore(state);
        }
        using var rim = new LinearGradientBrush(rect, Color.White, Color.FromArgb(96, 112, 150, 147), 65f);
        using var border = new Pen(rim, moving ? 3f : 1.6f);
        g.DrawPath(border, path);
        if (highlight is Point point) LensPaint.Glint(g, path, point, Px(128), 240);
    }

    void Illuminate(Point point)
    {
        if (!Visible || IsDisposed || !LensPaint.Motion) return;
        highlight = point;
        int width = Math.Min(Px(260), Width);
        int height = Math.Min(Px(44), Height);
        patchBounds = new Rectangle(Math.Clamp(point.X - width / 2, 0, Width - width), 0, width, height);
        if (moving || point.Y <= Px(16))
            patch.Sample(this, patchBounds, Px(17));
        else patch.Dispose();
        rest.Stop();
        rest.Start();
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Y < Px(36) || e.X < Px(12) || e.X > Width - Px(12) || e.Y > Height - Px(12))
            Illuminate(e.Location);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { rest.Dispose(); patch.Dispose(); }
        base.Dispose(disposing);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || Width == 0 || Height == 0) return;
        using var path = new GraphicsPath();
        path.AddRoundedRectangle(ClientRectangle, new Size(Px(14), Px(14)));
        Region = new Region(path);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == 0x0231) moving = true;
        if (m.Msg == 0x0232) { moving = false; Invalidate(); }
        if ((m.Msg == 0x03 && moving) || m.Msg == 0xA0)
            Illuminate(PointToClient(Cursor.Position));
        if (m.Msg != 0x84 || m.Result != 1) return; // WM_NCHITTEST on unused client space
        var point = PointToClient(new Point(unchecked((int)m.LParam)));
        int edge = Px(7);
        bool left = point.X < edge, right = point.X >= Width - edge;
        bool top = point.Y < edge, bottom = point.Y >= Height - edge;
        if (Resizable && (left || right || top || bottom))
        {
            if (top) m.Result = left ? 13 : right ? 14 : 12;
            else if (bottom) m.Result = left ? 16 : right ? 17 : 15;
            else m.Result = left ? 10 : 11;
        }
        else if (point.Y < Px(52)) m.Result = 2;
    }

    protected GlassButton AddButton(string text, Rectangle bounds, Action action, string? icon = null)
    {
        var button = new GlassButton { Text = text, Bounds = bounds, Symbol = icon };
        button.Click += (_, _) => action();
        Controls.Add(button);
        return button;
    }

    protected void DrawText(Graphics g, string text, Font font, Color color, int x, int y, int w, int h)
    {
        LensPaint.Text(g, text, font, color, new Rectangle(Px(x), Px(y), Px(w), Px(h)));
    }
}

sealed class GlassButton : Button
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? Symbol { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Selected
    {
        get => selected;
        set
        {
            if (selected == value) return;
            selected = value;
            if (IsSwitch && IsHandleCreated) Animate();
            else { travel = selected ? 1 : 0; Invalidate(); }
        }
    }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsSwitch { get; init; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color Swatch { get; init; }
    readonly System.Windows.Forms.Timer spring = new() { Interval = 16 };
    readonly LensPatch patch = new();
    bool hovered, pressed, selected;
    Point focus;
    float pressure, pressureSpeed, travel, travelSpeed;
    long lastFrame;

    public GlassButton()
    {
        spring.Tick += Tick;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Color.Black;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
    }

    void Animate()
    {
        if (Disposing || IsDisposed) return;
        if (!LensPaint.Motion)
        {
            spring.Stop();
            pressureSpeed = travelSpeed = 0;
            pressure = pressed ? 1 : 0;
            travel = selected ? 1 : 0;
            Invalidate();
            return;
        }
        if (spring.Enabled) return;
        lastFrame = Environment.TickCount64;
        spring.Start();
    }

    static bool Step(ref float value, ref float speed, float target, float dt)
    {
        speed += ((target - value) * 510 - speed * 31) * dt;
        value += speed * dt;
        if (Math.Abs(speed) > .04f || Math.Abs(target - value) > .002f) return true;
        value = target;
        speed = 0;
        return false;
    }

    void Tick(object? sender, EventArgs e)
    {
        if (!LensPaint.Motion) { Animate(); return; }
        long now = Environment.TickCount64;
        float dt = Math.Clamp((now - lastFrame) / 1000f, .001f, .025f);
        lastFrame = now;
        bool active = Step(ref pressure, ref pressureSpeed, pressed ? 1 : 0, dt);
        active |= Step(ref travel, ref travelSpeed, selected ? 1 : 0, dt);
        if (!active) spring.Stop();
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        hovered = true;
        focus = e.Location;
        if (LensPaint.Motion && Swatch.IsEmpty) patch.Sample(this, ClientRectangle, Height / 2);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hovered = false;
        patch.Dispose();
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        pressed = true;
        Animate();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (pressed && !Capture && !Disposing && !IsDisposed) { pressed = false; Animate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        pressed = false;
        Animate();
        base.OnMouseUp(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { spring.Dispose(); patch.Dispose(); }
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (!LensPaint.Motion || !LensPaint.Refraction) patch.Dispose();
        // A reused GDI buffer must have zero alpha outside the curved glass.
        g.Clear(Color.FromArgb(0, 0, 0, 0));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int press = (int)Math.Round(pressure * 2);
        var rect = new Rectangle(1 + press, 1 + press, Width - 3 - 2 * press, Height - 3 - press);
        if (rect.Height < 4 || rect.Width < 4) return;
        Point? light = hovered ? LensPaint.Motion ? focus : new Point(Width / 2, 0) : null;
        if (IsSwitch)
        {
            LensPaint.Surface(g, rect, rect.Height, Selected, light, pressure, patch.Image);
            float d = rect.Height - 5;
            float stretch = Math.Min(5, Math.Abs(travelSpeed) * .37f);
            float x = rect.Left + 2.5f + (rect.Width - rect.Height) * travel;
            var thumb = new RectangleF(x - stretch / 2, rect.Top + 2.5f, d + stretch, d);
            using var shade = new LinearGradientBrush(thumb, Color.White, Color.FromArgb(205, 228, 225), 80f);
            g.FillEllipse(shade, thumb);
            g.DrawEllipse(Pens.White, thumb);
            return;
        }
        if (!Swatch.IsEmpty)
        {
            using var fill = new LinearGradientBrush(rect, ControlPaint.Light(Swatch), Swatch, 72f);
            g.FillEllipse(fill, Rectangle.Inflate(rect, -4, -4));
            using var outline = new Pen(Selected ? LensPaint.Jade : Color.White, Selected ? 2 : 1);
            if (Selected || hovered || Focused) g.DrawEllipse(outline, rect);
            return;
        }

        LensPaint.Surface(g, rect, rect.Height, Selected, light, pressure, patch.Image);
        Color fg = !Enabled ? Color.Gray : Selected ? Color.White : LensPaint.Ink;
        using var glyph = Symbol == null ? null : new Font("Segoe MDL2 Assets", 11);
        LensPaint.Text(g, Symbol ?? Text, glyph ?? Font, fg, rect, true);
        if (Focused && ShowFocusCues)
        {
            using var pen = new Pen(fg) { DashStyle = DashStyle.Dot };
            g.DrawRoundedRectangle(pen, Rectangle.Inflate(rect, -3, -3), new Size(rect.Height, rect.Height));
        }
    }
}

sealed class GlassHint : GlassWindow
{
    readonly System.Windows.Forms.Timer timer = new();
    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var style = base.CreateParams;
            style.ExStyle |= 0x08000000 | 0x80;
            return style;
        }
    }

    public GlassHint()
    {
        timer.Tick += (_, _) => { timer.Stop(); Hide(); };
    }

    public void Present(string message, Point position, int duration = 0)
    {
        if (Text != message)
        {
            Text = message;
            ClientSize = TextRenderer.MeasureText(message, Font) + new Size(Px(28), Px(18));
            Invalidate();
        }
        var area = Screen.FromPoint(position).WorkingArea;
        int x = position.X + Px(14);
        int y = position.Y + Px(22);
        if (x + Width > area.Right) x = position.X - Width - Px(14);
        if (y + Height > area.Bottom) y = position.Y - Height - Px(14);
        Location = new Point(Math.Max(area.Left, x), Math.Max(area.Top, y));
        if (!Visible) Show();
        timer.Stop();
        if (duration > 0) { timer.Interval = duration; timer.Start(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        LensPaint.Text(e.Graphics, Text, Font, ForeColor, ClientRectangle, true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}
