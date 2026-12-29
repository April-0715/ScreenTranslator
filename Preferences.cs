using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

sealed record Preferences
{
    public bool Marker { get; init; } = true;
    public bool Locked { get; init; }
    public bool Refraction { get; init; } = true;
    public bool ReduceMotion { get; init; }
    public int Accent { get; init; }
    public bool Pinned { get; init; } = true;
    public bool SmartLayout { get; init; } = true;
    public bool Centered { get; init; }
    public int FontSize { get; init; } = 14;
    public int Speed { get; init; } = 1;
    public Keys Shortcut { get; init; } = Keys.Control | Keys.Alt | Keys.S;

    static readonly string FileName = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenTranslator", "settings.json");

    public static Preferences Load()
    {
        try
        {
            if (!File.Exists(FileName)) return new();
            var saved = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FileName)) ?? new();
            return saved with
            {
                FontSize = Math.Clamp(saved.FontSize, 10, 24),
                Speed = Math.Clamp(saved.Speed, 0, 2),
                Accent = Math.Clamp(saved.Accent, 0, 2),
                Shortcut = Hotkey.Valid(saved.Shortcut) ? saved.Shortcut : new Preferences().Shortcut
            };
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        File.WriteAllText(FileName + ".tmp", JsonSerializer.Serialize(this));
        File.Move(FileName + ".tmp", FileName, true);
    }
}

static class TranslationLayout
{
    const string Han = @"[\u3400-\u9fff\uf900-\ufaff]";
    static readonly Regex ExtraSpaces = new(
        $@"(?<={Han}) +(?={Han})| +(?=[，。！？；：、）》」』”])|(?<=[（《「『“]) +|(?<=[，。！？；：、]) +(?={Han})");
    static readonly Regex SentenceEnd = new(@"[。！？!?]+[”’」』）》]*");

    public static string Format(string text)
    {
        var result = new StringBuilder();
        foreach (string paragraph in text.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string line = ExtraSpaces.Replace(Regex.Replace(paragraph.Trim(), @"[ \t\u3000]+", " "), "");
            if (line.Length == 0) continue;
            if (result.Length > 0) result.AppendLine();
            // Break long passages only after a complete sentence, including its closing quotation.
            int start = 0;
            foreach (Match end in SentenceEnd.Matches(line))
            {
                int next = end.Index + end.Length;
                if (line.Length - start <= 32 || next - start < 14 || line.Length - next < 6) continue;
                if (line[end.Index] == '?' && end.Index > 0 && char.IsAsciiLetterOrDigit(line[end.Index - 1])
                    && char.IsAsciiLetterOrDigit(line[next])) continue;
                result.AppendLine(line[start..next].TrimStart());
                start = next;
            }
            result.Append(line[start..].TrimStart());
        }
        return result.ToString();
    }
}
