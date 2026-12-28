sealed class Selection : Form
{
    Point? anchor;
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
        BackColor = Color.Black;
        Opacity = 0.32;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right) { Close(); return; }
            anchor = e.Location;
            Capture = true;
        };
        MouseMove += (_, e) => UpdateBox(e.Location);
        MouseUp += (_, e) =>
        {
            UpdateBox(e.Location);
            if (RegionOnScreen.Width >= 16 && RegionOnScreen.Height >= 12)
                DialogResult = DialogResult.OK;
            else Close();
        };
    }

    void UpdateBox(Point p)
    {
        if (anchor is not Point a) return;
        RegionOnScreen = RectangleToScreen(Rectangle.FromLTRB(
            Math.Min(p.X, a.X), Math.Min(p.Y, a.Y), Math.Max(p.X, a.X), Math.Max(p.Y, a.Y)));
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (anchor is null) return;
        var box = RectangleToClient(RegionOnScreen);
        e.Graphics.FillRectangle(Brushes.LightCyan, box);
        using var border = new Pen(Color.Cyan, 4);
        e.Graphics.DrawRectangle(border, box);
    }
}
