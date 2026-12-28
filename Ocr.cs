using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using YamlDotNet.RepresentationModel;

sealed class Ocr : IDisposable
{
    readonly InferenceSession detector, reader;
    readonly string[] alphabet;
    public Ocr()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "models/ocr");
        using var file = File.OpenText(Path.Combine(root, "rec/inference.yml"));
        var yaml = new YamlStream();
        yaml.Load(file);
        var dict = (YamlSequenceNode)yaml.Documents[0].RootNode["PostProcess"]["character_dict"];
        alphabet = ["", .. dict.Children.Select(node => ((YamlScalarNode)node).Value!), " "];
        using var options = new SessionOptions { IntraOpNumThreads = 3, InterOpNumThreads = 1 };
        detector = new(Path.Combine(root, "det/inference.onnx"), options);
        try { reader = new(Path.Combine(root, "rec/inference.onnx"), options); }
        catch { detector.Dispose(); throw; }
    }

    public void Dispose()
    {
        detector.Dispose();
        reader.Dispose();
    }

    public static byte[] Pixels(Bitmap source, Rectangle crop, int width, int height)
    {
        using var image = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(image))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(source, new Rectangle(0, 0, width, height), crop, GraphicsUnit.Pixel);
        }
        var data = image.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, image.PixelFormat);
        var bytes = new byte[width * height * 4];
        Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        image.UnlockBits(data);
        return bytes;
    }

    static DenseTensor<float> Input(Bitmap frame, Rectangle crop, int width, int height, bool detect)
    {
        int stride = detect ? width : Math.Max(width, 320);
        var input = new DenseTensor<float>(new[] { 1, 3, height, stride });
        var pixels = Pixels(frame, crop, width, height);
        float[] mean = detect ? [0.485f, 0.456f, 0.406f] : [0.5f, 0.5f, 0.5f];
        float[] std = detect ? [0.229f, 0.224f, 0.225f] : [0.5f, 0.5f, 0.5f];
        var buffer = input.Buffer.Span;
        for (int c = 0; c < 3; c++)
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    buffer[(c * height + y) * stride + x] =
                        (pixels[(y * width + x) * 4 + c] / 255f - mean[c]) / std[c];
        return input;
    }

    // Horizontal DB regions: flood-fill the probability map and expand the shrunken text cores.
    static List<Rectangle> Boxes(float[] map, int w, int h, Size original)
    {
        var boxes = new List<Rectangle>();
        var queue = new Queue<int>();
        void Add(int i)
        {
            if (map[i] < 0.3f) return;
            queue.Enqueue(i);
            map[i] = -map[i];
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

    public string Read(Bitmap frame, CancellationToken token)
    {
        double scale = Math.Min(2, 1280.0 / Math.Max(frame.Width, frame.Height));
        int Align(int size) => Math.Max(32, (int)Math.Round(size * scale / 32) * 32);
        int w = Align(frame.Width), h = Align(frame.Height);
        var input = Input(frame, new Rectangle(Point.Empty, frame.Size), w, h, true);
        using var result = detector.Run([NamedOnnxValue.CreateFromTensor(detector.InputNames[0], input)]);
        var boxes = Boxes(result.First().AsTensor<float>().ToArray(), w, h, frame.Size);
        var lines = new List<string>();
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
                int best = 0;
                for (int j = 1; j < classes; j++)
                    if (row[j] > row[best]) best = j;
                if (best != 0 && best != last)
                {
                    line.Append(alphabet[best]);
                    confidence += row[best];
                    chars++;
                }
                last = best;
            }
            if (chars > 0 && confidence / chars >= 0.55) lines.Add(line.ToString());
        }
        return System.Text.RegularExpressions.Regex.Replace(string.Join(" ", lines).Trim(), @"\s+", " ");
    }
}
