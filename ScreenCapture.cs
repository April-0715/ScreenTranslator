using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// Owned by one sampling loop. The full frame and both comparison buffers are reused.
sealed class ScreenCapture : IDisposable
{
    readonly Point origin;
    readonly Graphics capture;
    readonly Bitmap preview;
    readonly Graphics shrink;
    readonly Rectangle bounds;
    byte[]? previous;
    byte[] current;

    readonly Bitmap frame;
    TextBlock[]? source;
    bool verifyBlank;
    int repeats, stillFrames;

    public int IntervalMs
    {
        get
        {
            if (verifyBlank) return 120;
            if (stillFrames >= 6) return 300;
            if (repeats >= 3) return 360;
            return 180;
        }
    }

    public ScreenCapture(Rectangle region)
    {
        origin = region.Location;
        frame = new Bitmap(region.Width, region.Height, PixelFormat.Format32bppRgb);
        capture = Graphics.FromImage(frame);
        bounds = new Rectangle(0, 0, Math.Min(480, region.Width), Math.Min(144, region.Height));
        preview = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppRgb);
        shrink = Graphics.FromImage(preview);
        shrink.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
        current = new byte[bounds.Width * bounds.Height * 4];
    }

    // null = no change, empty = confirmed disappearance, otherwise new text.
    public TextBlock[]? ReadChange(Ocr ocr, CancellationToken token)
    {
        bool changed = CaptureChanged();
        stillFrames = changed ? 0 : stillFrames + 1;
        if (!changed && !verifyBlank) return null;

        var line = ocr.Read(frame, token);
        token.ThrowIfCancellationRequested();
        if (!verifyBlank && line.Length == 0 && source is { Length: > 0 })
        {
            verifyBlank = true;
            return null;
        }
        verifyBlank = false;
        if (source != null && line.AsSpan().SequenceEqual(source))
        {
            repeats++;
            return null;
        }
        repeats = 0;
        source = line;
        return line;
    }

    bool CaptureChanged()
    {
        capture.CopyFromScreen(origin, Point.Empty, frame.Size);
        shrink.DrawImage(frame, bounds);
        var bits = preview.LockBits(bounds, ImageLockMode.ReadOnly, preview.PixelFormat);
        try { Marshal.Copy(bits.Scan0, current, 0, current.Length); }
        finally { preview.UnlockBits(bits); }

        // Compare against the last frame actually read, including cumulative slow changes.
        if (previous != null && !Changed(previous, current)) return false;
        previous ??= new byte[current.Length];
        (previous, current) = (current, previous);
        return true;
    }

    static bool Changed(byte[] a, byte[] b)
    {
        int changes = 0;
        for (int i = 0; i < a.Length; i += 4)
        {
            int delta = a[i] - b[i] + 2 * (a[i + 1] - b[i + 1]) + a[i + 2] - b[i + 2];
            if (Math.Abs(delta) > 32 && ++changes >= 3) return true;
        }
        return false;
    }

    public void Dispose()
    {
        shrink.Dispose();
        preview.Dispose();
        capture.Dispose();
        frame.Dispose();
    }
}
