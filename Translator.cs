using System.Diagnostics;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text.RegularExpressions;

readonly record struct TextBlock(string Text, bool CutLeft = false, bool CutRight = false);

sealed class Translator : IDisposable
{
    readonly string Model;
    readonly string Server;

    public Translator()
    {
        string root = AppContext.BaseDirectory;
        string config = Path.Combine(root, "paths.local.json");
        var paths = File.Exists(config)
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(config))
            : null;
        Model = Path.GetFullPath(paths?.GetValueOrDefault("Model") ?? "models/plamo-3-translate-0.8b-Q4_K_M.gguf", root);
        Server = Path.GetFullPath(paths?.GetValueOrDefault("Server") ?? "llama.cpp/llama-server.exe", root);
    }
    readonly HttpClient http = new(new HttpClientHandler { UseProxy = false })
    {
        BaseAddress = new Uri("http://127.0.0.1:8081/"),
        Timeout = TimeSpan.FromSeconds(60)
    };
    Process? process;
    bool ready;

    async Task Start(CancellationToken token)
    {
        if (process is null || process.HasExited)
        {
            ready = false;
            if (!File.Exists(Server))
                throw new FileNotFoundException($"请运行 Download.cmd 安装 llama.cpp，或检查 paths.local.json。\n{Server}");
            if (!File.Exists(Model) || new FileInfo(Model).Length != 573126848)
                throw new IOException($"PLaMo 模型缺失或不完整，请运行 Download.cmd。\n{Model}");
            if (IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(ep => ep.Port == 8081))
                throw new IOException("8081 端口已占用，请释放后继续");
            process?.Dispose();
            // One short translation at a time. Keep only the active slot's KV cache.
            process = Process.Start(new ProcessStartInfo(Server)
            {
                ArgumentList =
                {
                    "-m", Model, "--host", "127.0.0.1", "--port", "8081", "--alias", "plamo-3-translate",
                    "--jinja", "--no-prefill-assistant", "-c", "4096", "-np", "1", "-ngl", "99",
                    "-b", "256", "-ub", "128", "--poll", "0", "--threads-http", "2", "--no-ui", "--cache-ram", "0"
                },
                UseShellExecute = false, CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(Server)!
            })!;
        }
        if (ready) return;
        for (int retry = 0; retry < 200; retry++)
        {
            await Task.Delay(200, token);
            if (process.HasExited) throw new IOException($"PLaMo 启动失败 ({process.ExitCode})");
            try
            {
                using var response = await http.GetAsync("health", token);
                if (response.IsSuccessStatusCode) { ready = true; return; }
            }
            catch (HttpRequestException) { }
        }
        throw new TimeoutException("PLaMo 启动超时");
    }

    public async Task<string> Translate(TextBlock block, TranslationRules rules, string context, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // A partial word can look like a different word ("but" from "button").
        // Keep visible Latin fragments outside the translation request.
        string source = block.Text;
        string left = block.CutLeft ? Regex.Match(source, @"^[a-zA-Z]+").Value : "";
        source = source[left.Length..].TrimStart();
        string right = block.CutRight ? Regex.Match(source, @"[a-zA-Z]+$").Value : "";
        source = source[..^right.Length].TrimEnd();
        if (!source.Any(char.IsLetter))
            return (block.CutLeft ? "…" : "") + block.Text + (block.CutRight ? "…" : "");
        if (block.CutLeft) source = "…" + source;
        if (block.CutRight) source += "…";
        await Start(token);
        bool cutStart = Regex.IsMatch(source, @"^(?:…|\.{2,}|。{2,})");
        bool cutEnd = Regex.IsMatch(source, @"(?:…|\.{2,}|。{2,}|—)$");
        // PLaMo treats system text as reference material. Keep the fragment
        // markers in the input and stop at the first output line.
        using var response = await http.PostAsJsonAsync("v1/chat/completions", new
        {
            model = "plamo-3-translate",
            messages = new[] { new { role = "user", content = source } },
            chat_template_kwargs = rules.Options(source, context),
            temperature = 0, stop = new[] { "\n" },
            max_tokens = Math.Clamp(source.Length * 3, 48, 768)
        }, token);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"翻译服务返回 {(int)response.StatusCode}，请重试。");
        using var json = await response.Content.ReadFromJsonAsync<JsonDocument>(token);
        var choice = json!.RootElement.GetProperty("choices")[0];
        var text = choice.GetProperty("message").GetProperty("content").GetString()?.Trim();
        // A failed fragment must not pause monitoring or discard the other rows.
        if (string.IsNullOrEmpty(text) || !TranslationRules.Valid(source, text) ||
            (choice.TryGetProperty("finish_reason", out var reason) && reason.GetString() == "length"))
            return block.Text;
        if (left.Length > 0) text = "…" + left + " " + text.TrimStart('…', '.', '。');
        if (right.Length > 0) text = text.TrimEnd('…', '.', '。') + " " + right + "…";
        if (cutEnd && !Regex.IsMatch(text, @"(?:…|\.{2,}|。{2,}|—)$"))
            text = text.TrimEnd('。', '.') + "…";
        if (cutStart && !Regex.IsMatch(text, @"^(?:…|\.{2,}|。{2,})")
            && !text.EndsWith('…')) text = "…" + text;
        return text;
    }

    public void Dispose()
    {
        http.Dispose();
        if (process is null) return;
        try
        {
            if (!process.HasExited) { process.Kill(); process.WaitForExit(2000); }
        }
        catch (InvalidOperationException) { }
        process.Dispose();
    }
}
