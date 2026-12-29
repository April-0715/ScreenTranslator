using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

static class LensPaint
{
    public static readonly Color Ink = Color.FromArgb(28, 57, 55);
    public static readonly Color Jade = Color.FromArgb(28, 100, 88);
    public static bool Motion { get; private set; } = true;
    public static bool Refraction { get; private set; } = true;

    public static void Configure(Preferences p)
    {
        Motion = !p.ReduceMotion && SystemInformation.IsMenuAnimationEnabled;
        Refraction = p.Refraction && !SystemInformation.HighContrast;
    }

    public static void Glint(Graphics g, GraphicsPath outline, Point point, int size, int alpha)
    {
        using var spot = new GraphicsPath();
        spot.AddEllipse(point.X - size, point.Y - size, 2 * size, 2 * size);
        using var light = new PathGradientBrush(spot)
        {
            CenterColor = Color.FromArgb(alpha, Color.White),
            SurroundColors = [Color.FromArgb(0, Color.White)]
        };
        using var pen = new Pen(light, 3);
        g.DrawPath(pen, outline);
    }

    public static void Surface(Graphics g, Rectangle rect, int radius, bool selected,
        Point? focus, float pressure, Bitmap? optics = null)
    {
        if (rect.Width < 2 || rect.Height < 2) return;
        using var shape = new GraphicsPath();
        shape.AddRoundedRectangle(rect, new Size(radius, radius));
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var fill = new LinearGradientBrush(rect,
            selected ? Color.FromArgb(239, 62, 138, 122) : Color.FromArgb(focus == null ? 132 : 188, Color.White),
            selected ? Color.FromArgb(250, 19, 76, 69) : Color.FromArgb(85, 181, 214, 216), 85f);
        g.FillPath(fill, shape);
        if (optics != null)
        {
            g.SetClip(shape, CombineMode.Intersect);
            g.DrawImageUnscaled(optics, Point.Empty);
            g.Restore(state);
            state = g.Save();
        }
        using var shine = new LinearGradientBrush(rect, Color.White, Color.Transparent, 90f);
        shine.InterpolationColors = new ColorBlend
        {
            Positions = [0, .15f, .48f, .82f, 1],
            Colors = [Color.FromArgb(125, Color.White), Color.FromArgb(19, Color.White),
                Color.FromArgb(0, Color.White), Color.FromArgb(12, Ink), Color.FromArgb(82, Color.White)]
        };
        g.FillPath(shine, shape);
        using var rim = new LinearGradientBrush(rect, Color.White, Color.FromArgb(70, 105, 132, 134), 67f);
        using var edge = new Pen(rim, 1.4f);
        g.DrawPath(edge, shape);
        if (focus is Point p) Glint(g, shape, p, Math.Max(38, rect.Height), (int)(180 + 65 * pressure));
        g.Restore(state);
    }

    public static void Text(Graphics g, string text, Font font, Color color, Rectangle rect, bool center = false)
    {
        using var brush = new SolidBrush(color);
        using var format = new StringFormat
        {
            Alignment = center ? StringAlignment.Center : StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap,
            Trimming = StringTrimming.EllipsisCharacter
        };
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.DrawString(text, font, brush, rect, format);
    }
}

// Transient sample of the background under a single interacting surface. The
// compositor excludes our own windows; the sample never goes to OCR or disk.
sealed class LensPatch : IDisposable
{
    Bitmap? image;
    int[] source = [], warped = [];
    long lastSample;

    public Bitmap? Image => LensPaint.Motion && LensPaint.Refraction ? image : null;

    public void Sample(Control control, Rectangle local, int radius)
    {
        if (!LensPaint.Refraction || control.FindForm() is not GlassWindow { Excluded: true }
            || local.Width < 4 || local.Height < 4 || local.Width * local.Height > 64000) return;
        long now = Environment.TickCount64;
        if (image != null && now - lastSample < 64 && image.Size == local.Size) return;
        lastSample = now;
        int w = local.Width, h = local.Height;
        if (image?.Size != local.Size)
        {
            image?.Dispose();
            image = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            source = new int[w * h];
            warped = new int[w * h];
        }
        try
        {
            using var copy = Graphics.FromImage(image);
            copy.CopyFromScreen(control.PointToScreen(local.Location), Point.Empty, local.Size);
        }
        catch (System.ComponentModel.Win32Exception) { Dispose(); return; }

        var data = image.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, image.PixelFormat);
        try
        {
            Marshal.Copy(data.Scan0, source, 0, source.Length);
            Warp(local, control.ClientSize, Math.Clamp(radius, 2, Math.Min(w, h) / 2));
            Marshal.Copy(warped, 0, data.Scan0, warped.Length);
        }
        finally { image.UnlockBits(data); }
    }

    // The vector from the rounded rectangle's inner core to a pixel gives its
    // surface normal. Bend only the curved lip and fade to clear at the centre.
    void Warp(Rectangle sample, Size full, int r)
    {
        int w = sample.Width, h = sample.Height;
        Array.Clear(warped);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int u = sample.X + x, v = sample.Y + y;
            float dx = u - Math.Clamp(u, r, full.Width - r);
            float dy = v - Math.Clamp(v, r, full.Height - r);
            float t = MathF.Sqrt(dx * dx + dy * dy) / r;
            if (t <= 0 || t > 1) continue;
            float bend = t * t * 0.88f;
            int sx = Math.Clamp((int)MathF.Round(x - dx * bend), 0, w - 1);
            int sy = Math.Clamp((int)MathF.Round(y - dy * bend), 0, h - 1);
            int pixel = source[sy * w + sx];
            // A partial title-bar sample has no physical edges at its cut lines.
            if (sample.Left > 0) t *= Math.Min(1f, x / (2f * r));
            if (sample.Right < full.Width) t *= Math.Min(1f, (w - x - 1) / (2f * r));
            if (sample.Bottom < full.Height) t *= Math.Min(1f, (h - y - 1) / r);
            int alpha = (int)(112 * t);
            int red = ((pixel >> 16) & 255) * alpha / 255;
            int green = ((pixel >> 8) & 255) * alpha / 255;
            int blue = (pixel & 255) * alpha / 255;
            warped[y * w + x] = (alpha << 24) | (red << 16) | (green << 8) | blue;
        }
    }

    public void Dispose()
    {
        if (image == null) return;
        image?.Dispose();
        image = null;
        source = warped = [];
    }
}
