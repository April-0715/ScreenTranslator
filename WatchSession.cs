using System.Diagnostics;

record WatchUpdate(string Status, string? Text = null, bool Failed = false);

// UI commands are serialized. Only the worker owns the models, capture and translation cache.
sealed class WatchSession
{
    const int CacheLimit = 64;
    readonly Dictionary<TextBlock, string> cache = new();
    readonly Queue<TextBlock> order = new();
    Task worker = Task.CompletedTask;
    CancellationTokenSource? active;
    Ocr? ocr;
    Translator? translator;

    public volatile int Speed = 1;
    public bool Running => active != null;

    public void Start(Rectangle region, Action<WatchUpdate> display)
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
            cache.Clear();
            order.Clear();
        });
        return worker;
    }

    async Task MonitorArea(Rectangle region, IProgress<WatchUpdate> progress, CancellationToken token)
    {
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
                    pending = TranslateAsync(line, progress, request.Token);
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

    async Task TranslateAsync(TextBlock[] source, IProgress<WatchUpdate> progress, CancellationToken token)
    {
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
            if (!block.Text.Any(char.IsLetter))
            {
                blocks[i] = block.Text;
                continue;
            }
            if (cache.TryGetValue(block, out var cached))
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
            blocks[i] = await translator.Translate(block, token);
            token.ThrowIfCancellationRequested();
            if (cache.Count == CacheLimit) cache.Remove(order.Dequeue());
            order.Enqueue(block);
            cache.Add(block, blocks[i]);
        }
        progress.Report(new("监控中", string.Join(Environment.NewLine, blocks)));
    }
}
