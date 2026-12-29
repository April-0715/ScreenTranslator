using System.Diagnostics;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Text.Json;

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
                throw new FileNotFoundException($"找不到 llama-server.exe，请检查 paths.local.json。\n{Server}");
            if (!File.Exists(Model) || new FileInfo(Model).Length != 573126848)
                throw new IOException($"PLaMo 模型缺失或下载未完成。\n{Model}");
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

    public async Task<string> Translate(string source, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await Start(token);
        using var response = await http.PostAsJsonAsync("v1/chat/completions", new
        {
            model = "plamo-3-translate",
            messages = new[] { new { role = "user", content = source } },
            chat_template_kwargs = new { target_lang = "zh-hans" },
            temperature = 0, max_tokens = 768
        }, token);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"翻译服务返回 {(int)response.StatusCode}，请重试。");
        using var json = await response.Content.ReadFromJsonAsync<JsonDocument>(token);
        var choice = json!.RootElement.GetProperty("choices")[0];
        var text = choice.GetProperty("message").GetProperty("content").GetString()?.Trim();
        if (choice.TryGetProperty("finish_reason", out var reason) && reason.GetString() == "length")
            throw new InvalidDataException("译文超过长度限制，请缩小选区。");
        if (string.IsNullOrEmpty(text)) throw new InvalidDataException("未获得译文，请重试。");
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
