using System.Drawing.Drawing2D;

// A hollow, click-through window. Only move an edge inside the selection when
// Windows can exclude the overlay from capture and the screen ends at that edge.
sealed class RegionMarker : Form
{
    Color accent;
    bool paused;
    int inset;

    public RegionMarker()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.Black;
        TransparencyKey = Color.Black;
        Opacity = 0.95;
        DoubleBuffered = true;
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var style = base.CreateParams;
            style.ExStyle |= 0x08000000 | 0x20 | 0x80; // NOACTIVATE, TRANSPARENT, TOOLWINDOW
            return style;
        }
    }

    public void Mark(Rectangle area, Color color, bool isPaused)
    {
        accent = color;
        paused = isPaused;
        int margin = LogicalToDeviceUnits(6);
        var bounds = Rectangle.Inflate(area, margin, margin);
        bool excluded = GlassWindow.SetWindowDisplayAffinity(Handle, 0x11);
        if (excluded && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            var monitor = Screen.FromRectangle(area).Bounds;
            bounds.Intersect(monitor.Contains(area) ? monitor : SystemInformation.VirtualScreen);
        }
        if (!Visible || Bounds != bounds)
        {
            Bounds = bounds;
            inset = margin;
            using var ring = new Region(ClientRectangle);
            ring.Exclude(Rectangle.Inflate(ClientRectangle, -inset, -inset));
            Region = ring.Clone();
            if (!Visible) Show();
            Bounds = bounds;
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = Rectangle.Inflate(ClientRectangle, -inset / 2, -inset / 2);
        int radius = Math.Min(inset * 2, Math.Min(rect.Width, rect.Height) / 2);
        using var path = new GraphicsPath();
        path.AddRoundedRectangle(rect, new Size(radius, radius));
        using var rim = new Pen(Color.FromArgb(28, 37, 48), inset * 0.7f);
        using var stroke = new Pen(accent, inset / 3f);
        if (paused) stroke.DashStyle = DashStyle.Dash;
        g.DrawPath(rim, path);
        g.DrawPath(stroke, path);
    }
}
