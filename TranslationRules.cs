using System.Text.Json;
using System.Text.RegularExpressions;

sealed class TranslationRules
{
    readonly Dictionary<string, string> terms = new(StringComparer.OrdinalIgnoreCase);
    static readonly Regex Protected = new(
        @"https?://[^\s<>，。！？]+|[a-z]:\\[^\r\n]+|[\w.+-]+@[\w.-]+\.\w+|(?:Ctrl|Alt|Shift|Win)(?:\+\w+)+|\{[\w.]+\}|%(?:\d+\$)?[sdf]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Numbers = new(@"[0-9]+(?:\.[0-9]+)?%?");
    static readonly Regex Loop = new(@"(.{3,32}?)\1{3,}", RegexOptions.None,
        TimeSpan.FromMilliseconds(30));

    public static TranslationRules Load()
    {
        var rules = new TranslationRules();
        var path = Path.Combine(AppContext.BaseDirectory, "glossary.json");
        try
        {
            using var input = File.Exists(path) ? File.OpenRead(path) :
                typeof(TranslationRules).Assembly.GetManifestResourceStream("glossary.json")!;
            var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(input);
            if (entries != null)
                foreach (var (key, value) in entries)
                    if (key.Trim().Length is > 0 and <= 80 && value?.Trim().Length is > 0 and <= 80
                        && !key.Contains("<|plamo:") && !value.Contains("<|plamo:"))
                        rules.terms[key.Trim()] = value.Trim();
        }
        catch (JsonException e) { throw new InvalidDataException($"glossary.json 格式错误，请检查第 {e.LineNumber + 1} 行。"); }
        return rules;
    }

    public string? Direct(TextBlock block)
    {
        var s = block.Text;
        if (!block.CutLeft && !block.CutRight && terms.TryGetValue(s, out var term)) return term;
        if (!s.Any(char.IsLetter) || s.Contains("<|plamo:") ||
            (Regex.IsMatch(s, @"[这们个没为说吗请选开关现还过进简译]") &&
             Regex.IsMatch(s, @"^[\p{IsCJKUnifiedIdeographs}\p{P}\p{N}\p{Zs}]+$")) ||
            Regex.IsMatch(s, @"^(?:[A-Za-z_]\w*\([^)]*\);?|[A-Z]{1,5}:\s*[\d./% ]+)$") ||
            Protected.Match(s).Length == s.Length) return s;
        return null;
    }

    public Dictionary<string, object> Options(string source, string context)
    {
        var options = new Dictionary<string, object> { ["target_lang"] = "zh-hans" };
        if (context.Length > 0) options["context"] = context;
        var matches = new List<object>();
        foreach (var (key, value) in terms)
        {
            int i = source.IndexOf(key, StringComparison.OrdinalIgnoreCase);
            if (i < 0) continue;
            int end = i + key.Length;
            if ((i > 0 && char.IsAsciiLetterOrDigit(source[i-1]) && char.IsAsciiLetter(key[0])) ||
                (end < source.Length && char.IsAsciiLetterOrDigit(source[end]) && char.IsAsciiLetter(key[^1]))) continue;
            matches.Add(new { source = source[i..end], target = value });
            if (matches.Count == 8) break;
        }
        if (matches.Count > 0) options["glossary"] = matches;
        return options;
    }

    public static bool Valid(string source, string text)
    {
        if (text.Length > Math.Max(36, source.Length * 3)) return false;
        foreach (Match m in Protected.Matches(source))
            if (!text.Contains(m.Value, StringComparison.OrdinalIgnoreCase)) return false;
        if ((source.Any(char.IsDigit) || text.Any(char.IsDigit)) &&
            !Digits(source).Order().SequenceEqual(Digits(text).Order())) return false;
        try { return !Loop.IsMatch(text) || Loop.IsMatch(source); }
        catch (RegexMatchTimeoutException) { return false; }
    }

    static IEnumerable<string> Digits(string s) =>
        Numbers.Matches(s.Replace('％', '%')).Select(m => m.Value);
}

// Only use nearby, completed utterances from this selection. Never feed a
// partial translation back into the next request.
sealed class SubtitleHistory
{
    readonly Queue<string> recent = new();
    long last;
    public static bool Growing(string previous, TextBlock block) =>
        previous.Length > 0 && block.Text.Length > previous.Length &&
        block.Text.StartsWith(previous, StringComparison.Ordinal) && !Complete(block);

    static bool Complete(TextBlock block) =>
        !block.CutLeft && !block.CutRight && block.Text.Length is >= 2 and <= 160 &&
        !block.Text.Contains("<|plamo:") && Regex.IsMatch(block.Text, @"(?<![.…])[.!?。！？][」』”""]?$");

    public string Context(TextBlock[] rows, long now)
    {
        if (now - last > 12000 || rows.Length > 1) recent.Clear();
        if (rows.Length == 1 && !Complete(rows[0]) && !rows[0].CutLeft && !rows[0].CutRight
            && Regex.IsMatch(rows[0].Text, @"^[A-Z][a-z]+(?: [A-Z][a-z]+){0,2}$"))
            recent.Clear();
        if (rows.Length != 1 || !Complete(rows[0])) return "";
        var s = rows[0].Text;
        if (recent.Count == 0) return "";
        var previous = recent.Last();
        // Short replies, pronouns and question/answer pairs benefit from context.
        // Two unrelated statements should not set each other's tone.
        if (Japanese(s) != Japanese(previous) || recent.Contains(s) ||
            !(Regex.IsMatch(previous, @"[?？][」』”""]?$") ||
              Regex.IsMatch(s, @"(?i)\b(it|its|this|that|they|them|he|she|him|her|those|these)\b|^(はい|いいえ|うん|いいよ|そう|それ|あれ|これ|彼|彼女)")))
            recent.Clear();
        return string.Join("\n", recent);
    }

    static bool Japanese(string s) => Regex.IsMatch(s, @"[ぁ-ヿ]");
    public void Remember(TextBlock block, long now)
    {
        if (!Complete(block)) return;
        if (recent.Count == 2) recent.Dequeue();
        recent.Enqueue(block.Text);
        last = now;
    }
}

