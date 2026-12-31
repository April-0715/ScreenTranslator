using System.Diagnostics;

static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

static string Group(string a, string b, bool cut = false, int y = 48)
{
    var rows = Ocr.GroupLines([(new(5, 0, 270, 31), new(a, false, cut)), (new(7, y, 250, 32), new(b))], 300);
    return string.Join("|", rows.Select(t => t.Text));
}

Check(Group("New Game", "Load Game") == "New Game|Load Game", "menu");
Check(Group("new game", "load game") == "new game|load game", "lowercase menu");
Check(Group("Please select", "a folder.") == "Please select a folder.", "short wrapped sentence");
Check(Group("I thought", "you knew.") == "I thought you knew.", "wrapped pronoun");
Check(Group("Save changes.", "open settings") == "Save changes.|open settings", "sentence boundary");
Check(Group("You can choose", "English or Japanese.") == "You can choose English or Japanese.", "capitalized continuation");
Check(Group("Please wait", "Loading files") == "Please wait|Loading files", "status rows");
Check(Group("Open Settings", "Want to continue?") == "Open Settings|Want to continue?", "menu and prompt");
Check(Group("前の文章はここで終わります。", "次の文章です。") == "前の文章はここで終わります。|次の文章です。", "Japanese sentence boundary");
Check(Group("今日は天気が良いので", "散歩に行きます。") == "今日は天気が良いので散歩に行きます。", "Japanese wrap");
var prose = Ocr.GroupLines([
    (new(11, 6, 757, 23), new("波のように寄せては返し、い")),
    (new(11, 34, 364, 24), new("つしか遠い場所へ。")),
    (new(11, 79, 757, 21), new("風の音を聞きながら、私はその前")),
    (new(11, 106, 757, 23), new("に座った。夏の日々はもうずい")),
    (new(10, 134, 78, 25), new("ぶん遠い。")),
    (new(11, 178, 698, 24), new("庭の柿の木が実をつけている。")),
    (new(11, 222, 757, 24), new("風景を見ながら記憶とい")),
    (new(13, 251, 755, 23), new("うものを胸にしまって、また歩き出")),
    (new(11, 277, 76, 26), new("すために。"))], 820);
Check(prose.Length == 4 && prose[0].Text.Contains("いつしか") && prose[1].Text.Contains("その前に")
    && prose[1].Text.EndsWith("ずいぶん遠い。") && prose[3].Text.Contains("というもの")
    && prose[3].Text.EndsWith("歩き出すために。"), "nine visual rows, four Japanese paragraphs");
using (var edge = new Bitmap(100, 30))
using (var g = Graphics.FromImage(edge))
{
    g.Clear(Color.White);
    g.FillRectangle(Brushes.Black, 94, 10, 5, 4);
    Check(!Ocr.EdgeHasInk(edge, new(0, 0, 100, 30), 99), "one pixel of whitespace is not clipping");
    g.FillRectangle(Brushes.Black, 99, 10, 1, 4);
    Check(Ocr.EdgeHasInk(edge, new(0, 0, 100, 30), 99), "stroke crosses edge");
}
Check(Group("I never thought that", "we would meet again.") == "I never thought that we would meet again.", "wrap");
Check(Group("transla-", "tion") == "translation", "hyphenation");
Check(Group("This is a", "word", true) == "This is a|word", "clipped");
Check(Group("This is a", "word", y: 90) == "This is a|word", "separate paragraphs");
Check(Group("「まさか、こんなところで", "あなたに会えるなんて……」") == "「まさか、こんなところであなたに会えるなんて……」", "Japanese quote");
Check(SubtitleHistory.Growing("I want", new("I want to")), "typing");
Check(!SubtitleHistory.Growing("I want", new("I want to go.")), "no wait on completion");
Check(TranslationRules.Valid("12% and 3.50", "3.50 和 12％"), "numbers");
Check(!TranslationRules.Valid("HP 12/30", "生命值 12"), "missing number");
Check(!TranslationRules.Valid("Press Ctrl+C", "请按 Ctrl+V"), "shortcut");
Check(!TranslationRules.Valid("OK", "没问题没问题没问题没问题"), "loop");
var history = new SubtitleHistory();
history.Remember(new("I won the game!"), 1000);
Check(history.Context([new("You nailed it!")], 1100) == "I won the game!", "context");
Check(history.Context([new("You nailed it!")], 14000) == "", "timeout");
history.Remember(new("I won the game!"), 15000);
Check(history.Context([new("Save"), new("Exit")], 15500) == "" &&
      history.Context([new("You nailed it!")], 15600) == "", "menu resets history");

var session = new WatchSession();
var defaults = new Preferences();
Check(!defaults.Glossary && !defaults.ContextMemory, "optional rules off by default");
using (var icon = TrayApp.CreateIcon())
using (var image = icon.ToBitmap())
    Check(image.GetPixel(0, 0).ToArgb() == Color.White.ToArgb(), "white tray background");
session.ResetArea(defaults);
var sink = new Sink();
using (var cancel = new CancellationTokenSource())
{
    var pending = session.TranslateAsync([new("I want to")], sink, cancel.Token, true);
    cancel.Cancel();
    try { await pending; } catch (OperationCanceledException) { }
    Check(pending.IsCanceled && sink.Text == null, "cancel partial subtitle");
}
await session.TranslateAsync([new("https://example.com/path"), new("Ctrl+C"), new("42%")], sink, default);
Check(sink.Text == "https://example.com/path\r\nCtrl+C\r\n42%", "literal rows");

if (!args.Contains("--live")) return;
try
{
    async Task Show(params TextBlock[] blocks)
    {
        var watch = Stopwatch.StartNew();
        await session.TranslateAsync(blocks, sink, default);
        Console.WriteLine($"{watch.Elapsed.TotalMilliseconds:F1} ms  {string.Join("|", blocks.Select(b => b.Text))} => {sink.Text?.ReplaceLineEndings("|")}");
        Check(!string.IsNullOrWhiteSpace(sink.Text), "non-empty");
    }

    await Show(new TextBlock("Load Game"));
    session.ResetArea(defaults with { Glossary = true });
    await Show(new TextBlock("Load Game"));
    Check(sink.Text == "读取存档", "enabled glossary");
    session.ResetArea(defaults with { ContextMemory = true });
    await Show(new TextBlock("Load Game"));
    await Show(new TextBlock("Hello world!"));
    await Show(new TextBlock("I just won the competition!"));
    await Show(new TextBlock("You nailed it!"));
    await Show(new TextBlock("Give me a break."));
    await Show(new TextBlock("Open the Main Menu to continue."));
    await Show(new TextBlock("Do not press Ctrl+C until 12:30."));
    Check(sink.Text!.Contains("12:30") && sink.Text.Contains("Ctrl+C"), "shortcut and time");
    using var ocr = new Ocr();
    using var font = new Font("Arial", 22);
    foreach (var lines in new[] { new[] { "New Game", "Load Game", "Settings" },
        new[] { "I never thought that", "we would meet again." }, new[] { "Please select a folder" } })
    {
        // Cut through a stroke, not through the blank column between letters.
        using var frame = new Bitmap(lines.Length == 1 ? 277 : 450, lines.Length * 48 + 12);
        using (var g = Graphics.FromImage(frame))
        {
            g.Clear(Color.White);
            for (int i = 0; i < lines.Length; i++) g.DrawString(lines[i], font, Brushes.Black, 8, 3 + 48 * i);
        }
        var watch = Stopwatch.StartNew();
        var rows = ocr.Read(frame, default);
        Console.WriteLine($"OCR {watch.Elapsed.TotalMilliseconds:F1} ms");
        Check(rows.Length == (lines.Length == 3 ? 3 : 1), "OCR grouping");
        if (lines.Length == 1) Check(rows[0].CutRight, "OCR clipped word");
        await Show(rows);
    }
}
finally { await session.StopAsync(); }

sealed class Sink : IProgress<WatchUpdate>
{
    public string? Text;
    public void Report(WatchUpdate update)
    {
        if (update.Text != null) Text = update.Text;
    }
}
