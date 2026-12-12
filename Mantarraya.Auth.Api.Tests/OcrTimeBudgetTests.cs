using System.Net;
using System.Text.Json;
using Mantarraya.Auth.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

internal static class OcrTimeBudgetTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("SPEC005 first OCR timeout consumes a single 30 second budget", () => Run(31, 0, true)),
        ("SPEC005 second OCR timeout returns usable partial without resetting budget", () => Run(25, 6, false)),
        ("SPEC005 two OCR readings fit the shared budget", () => Run(1, 1, false)),
        ("SPEC005 caller cancellation remains cancellation", Canceled),
        ("SPEC005 competing OCR identities remain ambiguous without merging", Conflicts)
    ];
    internal static MemoryStream Photo()
    {
        using var image = new Image<Rgb24>(8, 8);
        var stream = new MemoryStream();
        image.SaveAsPng(stream); stream.Position = 0; return stream;
    }
    private static void Run(int first, int second, bool expectTimeout)
    {
        var clock = new ManualClock();
        var handler = new BudgetHandler(clock, first, second);
        var document = new DocumentIntelligenceService(new FixedHttpClientFactory(new HttpClient(handler)), new StaticSecretProvider(), clock);
        var service = new IneOcrService(document, new(), NullLogger<IneOcrService>.Instance, clock);
        using var image = Photo();
        try
        {
            var r = service.AnalyzeAsync(image, "image/png", CancellationToken.None).GetAwaiter().GetResult();
            if (expectTimeout) throw new Exception("Expected timeout");
            if (!r.RequiereRevision || r.Nombre != "PERSONA" || handler.Posts != 2) throw new Exception("Partial result or two-reading bound lost");
        }
        catch (TimeoutException) when (expectTimeout) { if (handler.Posts != 1) throw new Exception("Timeout retried"); }
    }
    private static void Canceled()
    {
        var handler = new BudgetHandler(new(), 1, 1);
        var reader = new IneOcrService(new(new FixedHttpClientFactory(new HttpClient(handler)), new StaticSecretProvider()), new(), NullLogger<IneOcrService>.Instance);
        using var source = new CancellationTokenSource(); source.Cancel();
        using var image = Photo();
        try { reader.AnalyzeAsync(image,"image/png",source.Token).GetAwaiter().GetResult(); throw new Exception("Cancellation swallowed"); }
        catch (OperationCanceledException) { if (handler.Posts != 0) throw new Exception("Canceled upload"); }
    }
    private static void Conflicts()
    {
        var parser = new IneOcrParser();
        var a = parser.Parse("NOMBRE\nPRUEBA\nSINTETICA\nPERSONA");
        var b = parser.Parse("NOMBRE\nPRUEBA\nSINTETICA\nOTRA\nCURP TEST900101HDFABC09");
        var result = IneOcrService.CombineReadings(a,b);
        if (result.Nombre is not null || result.Curp is not null || result.EstadoCampos["nombre"]!="AMBIGUO" || !result.RequiereRevision)
            throw new Exception("Competing identities were merged or confirmed");
    }
    private sealed class BudgetHandler(ManualClock clock, int first, int second) : HttpMessageHandler
    {
        public int Posts { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.Method == HttpMethod.Post)
            {
                Posts++;
                clock.Advance(TimeSpan.FromSeconds(Posts == 1 ? first : second));
                token.ThrowIfCancellationRequested();
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted) { Headers = { { "Operation-Location", "https://example.test/operation" } } });
            }
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { status = "succeeded", analyzeResult = new { content = "NOMBRE\nPRUEBA\nSINTETICA\nPERSONA" } })) });
        }
    }
    private sealed class ManualClock : TimeProvider
    {
        private long ticks;
        private readonly List<ManualTimer> timers = [];
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() { lock (timers) return ticks; }
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(GetTimestamp());
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            timer.Change(dueTime, period);
            if (dueTime == TimeSpan.FromMilliseconds(900)) ThreadPool.QueueUserWorkItem(_ => Advance(dueTime));
            return timer;
        }
        public void Advance(TimeSpan time)
        {
            ManualTimer[] ready;
            lock (timers)
            {
                ticks += time.Ticks;
                ready = timers.Where(x => !x.Disposed && x.Due <= ticks).ToArray();
                foreach (var timer in ready) timer.Due = long.MaxValue;
            }
            foreach (var timer in ready) timer.Fire();
        }
        private sealed class ManualTimer(ManualClock owner, TimerCallback callback, object? state) : ITimer
        {
            public long Due = long.MaxValue;
            public bool Disposed;
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (owner.timers)
                {
                    if (Disposed) return false;
                    Due = dueTime == Timeout.InfiniteTimeSpan ? long.MaxValue : owner.ticks + dueTime.Ticks;
                    if (!owner.timers.Contains(this)) owner.timers.Add(this);
                    return true;
                }
            }
            public void Fire() { if (!Disposed) callback(state); }
            public void Dispose() { lock(owner.timers) Disposed = true; }
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
}
