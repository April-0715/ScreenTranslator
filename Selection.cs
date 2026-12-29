sealed class Selection : Form
{
    const int MinWidth = 16, MinHeight = 12;
    Point? anchor;
    Point pointer;
    Rectangle box;

    public Rectangle RegionOnScreen { get; private set; }

    public Selection()
    {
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
        Font = new Font("Microsoft YaHei UI", 10, FontStyle.Bold);
        Shown += (_, _) =>
        {
            Bounds = SystemInformation.VirtualScreen;
            pointer = PointToClient(Cursor.Position);
            Activate();
        };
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
                Invalidate();
            }
        };
    }

    void UpdateBox(Point p)
    {
        pointer = p;
        if (anchor is Point a)
            box = Rectangle.FromLTRB(Math.Min(p.X, a.X), Math.Min(p.Y, a.Y),
                Math.Max(p.X, a.X), Math.Max(p.Y, a.Y));
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (anchor != null)
        {
            e.Graphics.FillRectangle(Brushes.Fuchsia, box);
            using var border = new Pen(Color.MediumSpringGreen, 3);
            e.Graphics.DrawRectangle(border, box);
        }
        string hint = anchor == null ? "拖动框选文字  ·  Esc 取消" : $"{box.Width} × {box.Height}";
        var size = TextRenderer.MeasureText(hint, Font) + new Size(18, 10);
        var screen = RectangleToClient(Screen.FromPoint(PointToScreen(pointer)).Bounds);
        int x = Math.Min(pointer.X + 16, screen.Right - size.Width);
        int y = pointer.Y + size.Height + 24 < screen.Bottom ? pointer.Y + 20 : pointer.Y - size.Height - 16;
        var badge = new Rectangle(x, y, size.Width, size.Height);
        e.Graphics.FillRectangle(Brushes.Black, badge);
        TextRenderer.DrawText(e.Graphics, hint, Font, badge, Color.White,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
    }
}
