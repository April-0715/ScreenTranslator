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

    internal static readonly Color Mint = Color.FromArgb(125, 235, 205);
    internal static readonly Color Muted = Color.FromArgb(181, 195, 210);
    internal static readonly Color[] Palette = [Mint, Color.FromArgb(177, 161, 255), Color.FromArgb(255, 183, 115)];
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
        ForeColor = Color.WhiteSmoke;
        Font = new Font("Microsoft YaHei UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetWindowDisplayAffinity(Handle, 0x11);
        int dark = 1, rounded = 2;
        DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        DwmSetWindowAttribute(Handle, 33, ref rounded, sizeof(int));
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17134) || SystemInformation.HighContrast)
        {
            BackColor = Color.FromArgb(29, 38, 50);
            return;
        }

        // Keep the client background transparent to the compositor. Windows supplies the blur.
        DwmExtendFrameIntoClientArea(Handle, [-1, -1, -1, -1]);
        int acrylic = 3;
        DwmSetWindowAttribute(Handle, 38, ref acrylic, sizeof(int));
        int[] policy = [4, 2, unchecked((int)0xc535251a), 0]; // Acrylic, tint in ABGR
        var data = new CompositionData { Attribute = 19, Size = policy.Length * sizeof(int) };
        data.Policy = Marshal.AllocHGlobal(data.Size);
        try
        {
            Marshal.Copy(policy, 0, data.Policy, policy.Length);
            if (!SetWindowCompositionAttribute(Handle, ref data)) BackColor = Color.FromArgb(29, 38, 50);
        }
        catch (EntryPointNotFoundException) { BackColor = Color.FromArgb(29, 38, 50); }
        finally { Marshal.FreeHGlobal(data.Policy); }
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
        TextRenderer.DrawText(g, text, font, new Rectangle(Px(x), Px(y), Px(w), Px(h)), color,
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }
}

sealed class GlassButton : Button
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? Symbol { get; init; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Selected { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsSwitch { get; init; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color Swatch { get; init; }
    bool hovered;

    public GlassButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Color.Black;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        // A reused GDI buffer must have zero alpha outside the rounded shape.
        var surface = Parent?.BackColor ?? Color.Black;
        g.Clear(surface == Color.Black ? Color.FromArgb(0, 0, 0, 0) : surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(1, 1, Width - 3, Height - 3);
        Color mint = GlassWindow.Mint;
        var fg = !Enabled ? Color.Gray : Selected ? mint : ForeColor;
        if (IsSwitch)
        {
            int h = rect.Height;
            var radius = new Size(h, h);
            using var track = new SolidBrush(Selected ? mint : Color.FromArgb(85, Color.White));
            using var thumb = new SolidBrush(Selected ? Color.FromArgb(22, 64, 63) : Color.WhiteSmoke);
            g.FillRoundedRectangle(track, rect, radius);
            g.FillEllipse(thumb, Selected ? rect.Right - h + 3 : 4, 4, h - 6, h - 6);
            using var border = new Pen(Focused || hovered ? Color.White : Color.FromArgb(65, Color.White));
            g.DrawRoundedRectangle(border, rect, radius);
            return;
        }
        if (!Swatch.IsEmpty)
        {
            using var fill = new SolidBrush(Swatch);
            g.FillEllipse(fill, 5, 5, Width - 11, Height - 11);
            using var outline = new Pen(Selected ? Swatch : Color.FromArgb(85, Color.White), Selected ? 2 : 1);
            if (Selected || hovered || Focused) g.DrawEllipse(outline, rect);
            return;
        }

        int radiusPx = Math.Min(Height / 2, LogicalToDeviceUnits(12));
        var curve = new Size(radiusPx, radiusPx);
        int alpha = Selected ? 51 : hovered ? 55 : 25;
        using var tint = new LinearGradientBrush(rect, Color.FromArgb(alpha + 7, Selected ? mint : Color.White),
            Color.FromArgb(alpha - 9, Selected ? mint : Color.White), 80f);
        using var edge = new Pen(Focused && ShowFocusCues ? Color.White : Color.FromArgb(Selected ? 115 : 42, Selected ? mint : Color.White));
        g.FillRoundedRectangle(tint, rect, curve);
        g.DrawRoundedRectangle(edge, rect, curve);
        using var glyph = Symbol == null ? null : new Font("Segoe MDL2 Assets", 11);
        TextRenderer.DrawText(g, Symbol ?? Text, glyph ?? Font, rect, fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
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
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}
