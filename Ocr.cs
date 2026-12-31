using System.Drawing.Imaging;
using System.Numerics.Tensors;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

sealed class Ocr : IDisposable
{
    readonly InferenceSession detector, reader;
    readonly string[] alphabet;
    // Only the sampler calls Read. Both networks can share the same input storage.
    float[] values = [];
    byte[] pixels = [];

    public Ocr()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "models/ocr");
        if (!File.Exists(Path.Combine(root, "rec/inference.yml")) ||
            !File.Exists(Path.Combine(root, "rec/inference.onnx")) ||
            !File.Exists(Path.Combine(root, "det/inference.onnx")))
            throw new FileNotFoundException("缺少 OCR 模型，请先运行程序旁的 Download.cmd，完成后点击重试。");
        using var file = File.OpenText(Path.Combine(root, "rec/inference.yml"));
        alphabet = ReadAlphabet(file);
        using var options = new SessionOptions { IntraOpNumThreads = 2, InterOpNumThreads = 1 };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        detector = new(Path.Combine(root, "det/inference.onnx"), options);
        try { reader = new(Path.Combine(root, "rec/inference.onnx"), options); }
        catch { detector.Dispose(); throw; }
    }

    // Stream the large character list, keeping quoted punctuation and Unicode intact.
    static string[] ReadAlphabet(TextReader file)
    {
        var parser = new Parser(file);
        while (parser.MoveNext())
        {
            if (parser.Current is not Scalar { Value: "character_dict" }) continue;
            parser.MoveNext();
            parser.Consume<SequenceStart>();
            var symbols = new List<string> { "" }; // CTC blank
            while (parser.TryConsume<Scalar>(out var symbol)) symbols.Add(symbol.Value);
            parser.Consume<SequenceEnd>();
            symbols.Add(" ");
            return symbols.ToArray();
        }
        throw new InvalidDataException("识别字典缺失，请检查 models/ocr/rec/inference.yml。");
    }

    public void Dispose()
    {
        detector.Dispose();
        reader.Dispose();
    }

    DenseTensor<float> Input(Bitmap frame, Rectangle crop, int width, int height, bool detect)
    {
        int stride = detect ? width : Math.Max(width, 320);
        int plane = height * stride;
        if (values.Length < plane * 3) values = new float[plane * 3];
        if (pixels.Length < width * height * 4) pixels = new byte[width * height * 4];
        if (width != stride) Array.Clear(values, 0, plane * 3);

        using var image = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        var bounds = new Rectangle(0, 0, width, height);
        using (var g = Graphics.FromImage(image))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(frame, bounds, crop, GraphicsUnit.Pixel);
        }
        var data = image.LockBits(bounds, ImageLockMode.ReadOnly, image.PixelFormat);
        try { Marshal.Copy(data.Scan0, pixels, 0, width * height * 4); }
        finally { image.UnlockBits(data); }

        ReadOnlySpan<float> mean = detect ? [0.485f, 0.456f, 0.406f] : [0.5f, 0.5f, 0.5f];
        ReadOnlySpan<float> std = detect ? [0.229f, 0.224f, 0.225f] : [0.5f, 0.5f, 0.5f];
        for (int c = 0; c < 3; c++)
        {
            float scale = 1f / (255 * std[c]), bias = mean[c] / std[c];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    values[c * plane + y * stride + x] = pixels[(y * width + x) * 4 + c] * scale - bias;
        }
        return new DenseTensor<float>(values.AsMemory(0, 3 * plane), [1, 3, height, stride]);
    }

    // Horizontal DB regions: flood-fill the probability map and expand the shrunken text cores.
    static List<Rectangle> Boxes(Memory<float> probabilities, int w, int h, Size original)
    {
        var map = probabilities.Span;
        var boxes = new List<Rectangle>();
        var queue = new Queue<int>();
        void Add(int i)
        {
            ref float value = ref probabilities.Span[i];
            if (value < 0.3f) return;
            queue.Enqueue(i);
            value = -value;
        }
        for (int start = 0; start < map.Length; start++)
        {
            if (map[start] < 0.3f) continue;
            Add(start);
            int left = w, right = 0, top = h, bottom = 0, count = 0;
            double score = 0;
            while (queue.TryDequeue(out int i))
            {
                int x = i % w, y = i / w;
                left = Math.Min(left, x);
                right = Math.Max(right, x + 1);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y + 1);
                count++;
                score -= map[i];
                if (x > 0) Add(i - 1);
                if (x + 1 < w) Add(i + 1);
                if (y > 0) Add(i - w);
                if (y + 1 < h) Add(i + w);
            }
            int bw = right - left, bh = bottom - top;
            if (bw < 3 || bh < 3 || score < count * 0.6) continue;
            int pad = (int)Math.Ceiling(0.75 * bw * bh / (bw + bh));
            boxes.Add(Rectangle.FromLTRB(
                Math.Max(0, left - pad) * original.Width / w,
                Math.Max(0, top - pad) * original.Height / h,
                Math.Min(w, right + pad) * original.Width / w,
                Math.Min(h, bottom + pad) * original.Height / h));
        }
        // Join overlapping fragments on the same horizontal line before CTC decoding.
        var merged = new List<Rectangle>();
        foreach (var box in boxes.OrderBy(b => b.Left))
        {
            int index = merged.FindLastIndex(other =>
            {
                var overlap = Rectangle.Intersect(box, other);
                return overlap.Width > 0 && overlap.Height >= Math.Min(box.Height, other.Height) * 0.7;
            });
            if (index < 0) merged.Add(box);
            else merged[index] = Rectangle.Union(merged[index], box);
        }
        return merged;
    }

    // The detector shrinks text regions before recognition. Check the actual
    // glyph contrast at the crop edge, not just the padded bounding box.
    internal static bool EdgeHasInk(Bitmap frame, Rectangle box, int x)
    {
        // A glyph next to a blank outer column is still fully visible. Require
        // a stroke that reaches the boundary and continues into the selection.
        if (frame.Width < 3) return false;
        int step = x == 0 ? 1 : -1;
        int Light(int column, int y)
        {
            var c = frame.GetPixel(column, y);
            return c.R + 2 * c.G + c.B;
        }
        int background = Light(x, box.Top);
        if (Math.Abs(background - Light(x, box.Bottom - 1)) > 4 * 36) return false;
        int stroke = 0;
        for (int y = box.Top + box.Height / 6; y < box.Bottom - box.Height / 6; y++)
        {
            int delta = Light(x, y) - background;
            if (Math.Abs(delta) >= 4 * 60 &&
                Math.Abs(Light(x + step, y) - background - delta) < 4 * 60 &&
                (Light(x + 2 * step, y) - background) * Math.Sign(delta) >= 4 * 36)
                stroke++;
            else stroke = 0;
            if (stroke >= 2) return true;
        }
        return false;
    }

    public TextBlock[] Read(Bitmap frame, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        double scale = Math.Min(frame.Height < 80 ? 2 : 1.25, 1280.0 / Math.Max(frame.Width, frame.Height));
        int Align(int size) => Math.Max(32, (int)Math.Round(size * scale / 32) * 32);
        int w = Align(frame.Width), h = Align(frame.Height);
        var input = Input(frame, new Rectangle(Point.Empty, frame.Size), w, h, true);
        List<Rectangle> boxes;
        using (var result = detector.Run([NamedOnnxValue.CreateFromTensor(detector.InputNames[0], input)]))
        {
            var map = (DenseTensor<float>)result.First().AsTensor<float>();
            boxes = Boxes(map.Buffer, w, h, frame.Size);
        }
        var lines = new List<(Rectangle, TextBlock)>();
        foreach (var box in boxes.OrderBy(b => b.Top / 12).ThenBy(b => b.Left))
        {
            token.ThrowIfCancellationRequested();
            int width = Math.Clamp((int)Math.Ceiling(48.0 * box.Width / box.Height), 1, 3200);
            var text = Input(frame, box, width, 48, false);
            using var prediction = reader.Run([NamedOnnxValue.CreateFromTensor(reader.InputNames[0], text)]);
            var output = (DenseTensor<float>)prediction.First().AsTensor<float>();
            int classes = output.Dimensions[2];
            if (classes != alphabet.Length) throw new InvalidDataException($"字典 {alphabet.Length} 与模型 {classes} 不匹配");
            var line = new StringBuilder();
            int last = 0, chars = 0;
            double confidence = 0;
            for (int t = 0; t < output.Dimensions[1]; t++)
            {
                var row = output.Buffer.Span.Slice(t * classes, classes);
                int best = TensorPrimitives.IndexOfMax(row);
                if (best != 0 && best != last)
                {
                    line.Append(alphabet[best]);
                    confidence += row[best];
                    chars++;
                }
                last = best;
            }
            if (chars > 0 && confidence / chars >= 0.55)
            {
                string value = Regex.Replace(line.ToString().Trim(), @"\s+", " ");
                if (value.Length > 0)
                    lines.Add((box, new TextBlock(value,
                        box.Left <= 2 && char.IsLetter(value[0]) && EdgeHasInk(frame, box, 0),
                        frame.Width - box.Right <= 2 && char.IsLetter(value[^1]) && EdgeHasInk(frame, box, frame.Width - 1))));
            }
        }
        return GroupLines(lines, frame.Width);
    }

    internal static TextBlock[] GroupLines(IReadOnlyList<(Rectangle Bounds, TextBlock Block)> lines, int frameWidth = 0)
    {
        if (lines.Count == 0) return [];
        // The user may include large margins around the actual text column.
        int columnWidth = lines.Max(line => line.Bounds.Width);
        var result = new List<TextBlock>();
        Rectangle previous = default;
        foreach (var (current, block) in lines)
        {
            int height = Math.Min(previous.Height, current.Height);
            int gap = current.Top - previous.Bottom;
            bool filled = previous.Width >= columnWidth * 0.9 ||
                (frameWidth > 0 && previous.Right >= frameWidth - height);
            bool prose = filled && previous.Width >= height * 5;
            bool aligned = (Math.Abs(current.Left - previous.Left) <= height
                || Math.Abs(current.Left + current.Right - previous.Left - previous.Right) <= height)
                && Math.Abs(previous.Height - current.Height) <= height / 2
                && gap >= -height / 3 && gap <= height * 2 / 3;
            previous = current;
            if (result.Count == 0 || !aligned || block.CutLeft || result[^1].CutRight)
            {
                result.Add(block);
                continue;
            }

            // Require both layout and linguistic evidence before joining rows.
            var last = result[^1];
            string a = last.Text, b = block.Text;
            string? joined = null;
            if (char.IsAsciiLetter(b[0]) && !Regex.IsMatch(a, @"^(?:[-*•]|\d+[.)])\s"))
            {
                bool lower = char.IsAsciiLetterLower(b[0]);
                bool unfinished = a.EndsWith(',') || Regex.IsMatch(a,
                    @"(?i)\s(a|an|the|to|of|in|for|and|or|with|is|are|was|were|that|when|because|would|could|should)$");
                bool sentence = prose && char.IsAsciiLetter(a[^1]) && a.Contains(' ') &&
                    ((lower && a.Count(c => c == ' ') >= 4) ||
                     ((lower || a.Count(c => c == ' ') >= 2) && Regex.IsMatch(b, @"[.!?]$")));
                if (lower && a.Length > 1 && a.EndsWith('-') && char.IsAsciiLetter(a[^2]))
                    joined = a[..^1] + b;
                else if ((lower && unfinished) || sentence)
                    joined = a + " " + b;
            }
            else if (Regex.IsMatch(b, @"^[ぁ-ヿ一-鿿]"))
            {
                // Japanese can wrap inside a word, even before a very short final row.
                bool quote = a.LastIndexOf('「') > a.LastIndexOf('」') && b.Contains('」');
                bool particle = filled && a.Length >= 6 && Regex.IsMatch(a, @"[をがでとにはのへも]$");
                bool wrapped = prose && a.Length >= 10 && Regex.IsMatch(a, @"[ぁ-ん]") &&
                    Regex.IsMatch(a, @"[ぁ-ヿ一-鿿]$") && !Regex.IsMatch(a, @"(?:です|ます|ました)$");
                if (a.EndsWith('、') || quote || particle || wrapped) joined = a + b;
            }

            if (joined == null) result.Add(block);
            else result[^1] = new(joined, last.CutLeft, block.CutRight);
        }
        return result.ToArray();
    }
}
