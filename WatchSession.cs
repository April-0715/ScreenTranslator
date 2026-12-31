using System.Diagnostics;

record WatchUpdate(string Status, string? Text = null, bool Failed = false);

// UI commands are serialized. Only the worker owns the models, capture and translation cache.
sealed class WatchSession
{
    const int CacheLimit = 64;
    readonly record struct CacheKey(TextBlock Block, string Context);
    readonly Dictionary<CacheKey, string> cache = new();
    readonly Queue<CacheKey> order = new();
    TranslationRules rules = new();
    SubtitleHistory? history;
    Task worker = Task.CompletedTask;
    CancellationTokenSource? active;
    Ocr? ocr;
    Translator? translator;

    public volatile int Speed = 1;
    public bool Running => active != null;

    public void Start(Rectangle region, Preferences options, Action<WatchUpdate> display)
    {
        Pause();
        active = new CancellationTokenSource();
        var token = active.Token;
        IProgress<WatchUpdate> progress = new Progress<WatchUpdate>(update =>
        {
            if (!token.IsCancellationRequested) display(update);
        });
        var previous = worker;
        worker = Task.Run(async () =>
        {
            await previous;
            try
            {
                token.ThrowIfCancellationRequested();
                ResetArea(options);
                await MonitorArea(region, progress, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error)
            {
                translator?.Dispose();
                translator = null;
                string message = error switch
                {
                    OperationCanceledException => "翻译超时，请重试或缩小选区。",
                    System.Text.Json.JsonException => "请检查 paths.local.json 和本地翻译服务的 JSON 格式。",
                    _ => error.Message
                };
                progress.Report(new("已暂停", message, true));
            }
            finally
            {
                // A paused session must not retain context when settings change.
                history = null;
                cache.Clear();
                order.Clear();
            }
        });
    }

    public void Pause()
    {
        active?.Cancel();
        active?.Dispose();
        active = null;
    }

    public Task StopAsync()
    {
        Pause();
        var previous = worker;
        worker = Task.Run(async () =>
        {
            await previous;
            translator?.Dispose();
            translator = null;
            ocr?.Dispose();
            ocr = null;
            history = null;
            cache.Clear();
            order.Clear();
        });
        return worker;
    }

    internal void ResetArea(Preferences options)
    {
        history = options.ContextMemory ? new() : null;
        rules = options.Glossary ? TranslationRules.Load() : new();
        cache.Clear();
        order.Clear();
    }

    async Task MonitorArea(Rectangle region, IProgress<WatchUpdate> progress, CancellationToken token)
    {
        string previous = "";
        ocr ??= new Ocr();
        token.ThrowIfCancellationRequested();
        using var capture = new ScreenCapture(region);
        Task pending = Task.CompletedTask;
        CancellationTokenSource? request = null;

        async Task CancelPending()
        {
            request?.Cancel();
            try { await pending; }
            catch (OperationCanceledException) when (request?.IsCancellationRequested == true) { }
            finally
            {
                request?.Dispose();
                request = null;
                pending = Task.CompletedTask;
            }
        }

        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                long started = Stopwatch.GetTimestamp();
                var line = capture.ReadChange(ocr, token);
                if (line != null)
                {
                    await CancelPending();
                    token.ThrowIfCancellationRequested();
                    request = CancellationTokenSource.CreateLinkedTokenSource(token);
                    string current = line.Length == 1 ? line[0].Text : "";
                    bool growing = line.Length == 1 && SubtitleHistory.Growing(previous, line[0]);
                    previous = current;
                    pending = TranslateAsync(line, progress, request.Token, growing);
                }
                if (pending.IsFaulted || pending.IsCanceled) await pending;
                int interval = Speed switch
                {
                    0 => capture.IntervalMs * 2,
                    2 => Math.Min(120, capture.IntervalMs),
                    _ => capture.IntervalMs
                };
                int remaining = interval - (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                await Task.Delay(Math.Max(30, remaining), token);
            }
        }
        finally { await CancelPending(); }
    }

    internal async Task TranslateAsync(TextBlock[] source, IProgress<WatchUpdate> progress, CancellationToken token, bool growing = false)
    {
        if (growing) await Task.Delay(Speed switch { 0 => 240, 2 => 150, _ => 200 }, token);
        string context = history?.Context(source, Environment.TickCount64) ?? "";
        if (source.Length == 0)
        {
            progress.Report(new("等待文字", ""));
            return;
        }
        var blocks = new string[source.Length];
        bool announced = false;
        for (int i = 0; i < blocks.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var block = source[i];
            if (rules.Direct(block) is string direct)
            {
                blocks[i] = direct;
                continue;
            }
            var key = new CacheKey(block, context);
            if (cache.TryGetValue(key, out var cached))
            {
                blocks[i] = cached;
                continue;
            }
            if (!announced)
            {
                progress.Report(new(translator == null ? "启动翻译引擎…" : "翻译中…"));
                announced = true;
            }
            translator ??= new Translator();
            blocks[i] = await translator.Translate(block, rules, context, token);
            token.ThrowIfCancellationRequested();
            if (cache.Count == CacheLimit) cache.Remove(order.Dequeue());
            order.Enqueue(key);
            cache.Add(key, blocks[i]);
        }
        token.ThrowIfCancellationRequested();
        if (source.Length == 1 && blocks[0] != source[0].Text)
            history?.Remember(source[0], Environment.TickCount64);
        progress.Report(new("监控中", string.Join(Environment.NewLine, blocks)));
    }
}
