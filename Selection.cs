sealed class Selection : Form
{
    const int MinWidth = 16, MinHeight = 12;
    Point? anchor;
    readonly GlassHint hint = new();
    Rectangle box;

    public Rectangle RegionOnScreen { get; private set; }

    readonly Color accent;

    public Selection(Color accent)
    {
        this.accent = accent;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = SystemInformation.VirtualScreen;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        Cursor = Cursors.Cross;
        BackColor = Color.FromArgb(5, 10, 19);
        TransparencyKey = Color.Fuchsia;
        Opacity = 0.5;
        Shown += (_, _) =>
        {
            Bounds = SystemInformation.VirtualScreen;
            Activate();
            UpdateBox(PointToClient(Cursor.Position));
        };
        VisibleChanged += (_, _) => { if (!Visible) hint.Hide(); };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right) { Close(); return; }
            if (e.Button != MouseButtons.Left) return;
            anchor = e.Location;
            Capture = true;
            UpdateBox(e.Location);
        };
        MouseMove += (_, e) => UpdateBox(e.Location);
        MouseUp += (_, e) =>
        {
            if (anchor == null || e.Button != MouseButtons.Left) return;
            UpdateBox(e.Location);
            if (box.Width >= MinWidth && box.Height >= MinHeight)
            {
                RegionOnScreen = RectangleToScreen(box);
                DialogResult = DialogResult.OK;
            }
            else
            {
                anchor = null;
                box = Rectangle.Empty;
                UpdateBox(e.Location);
                Invalidate();
            }
        };
    }

    void UpdateBox(Point p)
    {
        if (anchor is Point a)
        {
            var old = box;
            box = Rectangle.FromLTRB(Math.Min(p.X, a.X), Math.Min(p.Y, a.Y),
                Math.Max(p.X, a.X), Math.Max(p.Y, a.Y));
            Invalidate(Rectangle.Inflate(old.IsEmpty ? box : Rectangle.Union(old, box), 8, 8));
        }
        hint.Present(anchor == null ? "拖动框选文字  ·  Esc 取消" : $"{box.Width} × {box.Height}", PointToScreen(p));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) hint.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (anchor != null)
        {
            var g = e.Graphics;
            g.FillRectangle(Brushes.Fuchsia, box);
            if (box.Width < 2 || box.Height < 2) return;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            int radius = Math.Min(LogicalToDeviceUnits(20), Math.Min(box.Width, box.Height));
            path.AddRoundedRectangle(Rectangle.Inflate(box, 3, 3), new Size(radius, radius));
            using var rim = new Pen(Color.White, 5);
            using var border = new Pen(accent, 3);
            g.DrawPath(rim, path);
            g.DrawPath(border, path);
            if (LensPaint.Motion) LensPaint.Glint(g, path, PointToClient(Cursor.Position), 80, 240);
        }
    }
}
