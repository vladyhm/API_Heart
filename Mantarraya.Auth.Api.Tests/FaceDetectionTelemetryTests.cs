using Mantarraya.Auth.Api.Services;
using Microsoft.ApplicationInsights;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;

internal static class FaceDetectionTelemetryTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("Face timing exports only safe request, stages and summary", SafeTelemetry),
        ("Face timing excludes all other endpoints and methods", ScopedMiddleware),
        ("Face timing preserves failed and cancelled stages", FailedStages),
        ("Face timing rejects arbitrary client identifiers", RejectsUntrustedId),
        ("Face timing isolates concurrent request contexts", ConcurrentContexts),
        ("Face timing disabled does not create headers or export", Disabled),
        ("Face timing missing destination retains local diagnostics", MissingConfiguration),
        ("Face timing invalid destination cannot block API", InvalidConfiguration),
        ("Face timing exporter failure cannot alter HTTP result", ExporterFailure),
        ("Face timing cancellation is recorded and propagated", CancelledMiddleware)
        ,("Face timing singleton resolves without global telemetry services", ResolvesFromDi)
    ];

    private static void SafeTelemetry()
    {
        using var fixture = new Fixture();
        var context = Context();
        const string attempt = "123456781234123412341234567890ab";
        context.Request.Headers["X-Turnno-Face-Attempt-Id"] = attempt;
        context.Request.QueryString = new QueryString("?secret=do-not-log");
        context.Request.Headers.Authorization = "Bearer do-not-log";
        context.User = new(new System.Security.Claims.ClaimsIdentity([new("employeeId", "do-not-log")]));
        async Task ExecuteFake(HttpContext ctx)
        {
            _ = await FaceDetectionTiming.MeasureAsync(FaceTimingStage.Configuration, async () =>
            {
                FaceDetectionTiming.CacheRead(false);
                FaceDetectionTiming.CacheRead(true);
                await Task.Yield();
                return "secret-never-exported";
            });
            _ = await FaceDetectionTiming.MeasureAsync(FaceTimingStage.Detect, () => Task.FromResult("person-never-exported"));
            FaceDetectionTiming.Outcome("COOLDOWN");
            ctx.Response.StatusCode = 409;
        }
        var middleware = new FaceDetectionTimingMiddleware(ExecuteFake);
        middleware.InvokeAsync(context, fixture.Telemetry).GetAwaiter().GetResult();
        var request = fixture.Channel.Items.OfType<RequestTelemetry>().Single();
        var summary = fixture.Channel.Items.OfType<EventTelemetry>().Single();
        Check(request.Duration >= TimeSpan.Zero && request.ResponseCode == "409", "Total/status missing.");
        Check(request.Url is null && request.Properties["Outcome"] == "COOLDOWN", "URL or business path invalid.");
        Check(summary.Metrics["CacheHits"] == 1 && summary.Metrics["CacheMisses"] == 1, "Cache not observed.");
        Check(summary.Metrics.ContainsKey("DetectMs") && summary.Metrics.ContainsKey("ConfigurationMs"), "Stage metrics missing.");
        Check(summary.Context.Operation.Id == context.Response.Headers["X-Turnno-Face-Trace-Id"], "Response correlation missing.");
        Check(summary.Context.GlobalProperties["AttemptId"] == attempt, "Attempt correlation missing.");
        foreach (var item in fixture.Channel.Items)
        {
            Check(item.Context.User.Id is null && item.Context.User.AuthenticatedUserId is null && item.Context.Session.Id is null,
                "User/session identity collected.");
            Check(item.Context.Operation.Id == request.Context.Operation.Id, "Operation correlation differs.");
            Check(!item.Context.GlobalProperties.Values.Any(v => v.Contains("do-not-log") || v.Contains("secret") || v.Contains("person")), "Sensitive metadata exported.");
        }
        foreach (var dependency in fixture.Channel.Items.OfType<DependencyTelemetry>())
            Check(string.IsNullOrEmpty(dependency.Data) && string.IsNullOrEmpty(dependency.Target) && dependency.Context.Operation.ParentId == request.Id,
                "Sensitive dependency target/data or invalid parent.");
        Check(FaceDetectionTiming.Current is null, "Ambient context leaked.");
    }

    private static void ScopedMiddleware()
    {
        using var fixture = new Fixture();
        foreach (var (path, method) in new[] { ("/api/rag-turnno/face-enrollment-service", "POST"), ("/api/rag-turnno/face-detection/identify", "GET") })
        {
            var context = Context(path, method);
            new FaceDetectionTimingMiddleware(ctx => { Check(FaceDetectionTiming.Current is null, "Outside scope measured."); return Task.CompletedTask; })
                .InvokeAsync(context, fixture.Telemetry).GetAwaiter().GetResult();
            Check(!context.Response.Headers.ContainsKey("X-Turnno-Face-Trace-Id"), "Outside scope header.");
        }
        Check(fixture.Channel.Items.Count == 0, "Outside scope exported.");
    }

    private static void FailedStages()
    {
        var session = new FaceTimingSession(null);
        using (FaceDetectionTiming.Begin(session))
        {
            try { FaceDetectionTiming.MeasureAsync<int>(FaceTimingStage.Detect, () => throw new InvalidOperationException("do-not-log")).GetAwaiter().GetResult(); }
            catch (InvalidOperationException) { }
            try { FaceDetectionTiming.MeasureAsync<int>(FaceTimingStage.Identify, () => throw new OperationCanceledException()).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { }
        }
        Check(session.Stages.Select(s => s.Result).SequenceEqual(["FAILED", "CANCELLED"]), "Lost failed/cancelled stages.");
    }

    private static void RejectsUntrustedId()
    {
        foreach (var input in new[] { "employee-123", "00000000000000000000000000000000", "sensitive-url", "12345678-1234-1234-1234-1234567890ab" })
            Check(new FaceTimingSession(input).AttemptId is null, "Untrusted ID accepted.");
    }

    private static void ConcurrentContexts() => Run().GetAwaiter().GetResult();
    private static async Task Run()
    {
        var sessions = Enumerable.Range(0, 10).Select(_ => new FaceTimingSession(null)).ToArray();
        await Task.WhenAll(sessions.Select(async session =>
        {
            using var scope = FaceDetectionTiming.Begin(session);
            await FaceDetectionTiming.MeasureAsync(FaceTimingStage.Detect, async () =>
            {
                await Task.Yield();
                Check(ReferenceEquals(FaceDetectionTiming.Current, session), "Concurrent context mixed.");
                FaceDetectionTiming.CacheRead(true);
                return 1;
            });
        }));
        Check(sessions.All(s => s.Stages.Count == 1 && s.CacheHits == 1), "Stages mixed across requests.");
        Check(FaceDetectionTiming.Current is null, "Concurrent ambient leaked.");
    }

    private static void Disabled()
    {
        using var telemetry = new FaceDetectionTelemetry(Config(new() { ["TurnnoFaceTelemetry:Enabled"] = "false" }), NullLogger<FaceDetectionTelemetry>.Instance);
        var context = Context();
        new FaceDetectionTimingMiddleware(ctx => Task.CompletedTask).InvokeAsync(context, telemetry).GetAwaiter().GetResult();
        Check(!telemetry.Enabled && !telemetry.ExportEnabled && context.Response.Headers.Count == 0, "Disable switch ignored.");
    }
    private static void MissingConfiguration()
    {
        using var telemetry = new FaceDetectionTelemetry(Config(new()), NullLogger<FaceDetectionTelemetry>.Instance);
        Check(telemetry.Enabled && !telemetry.ExportEnabled, "Missing destination requires local-only mode.");
        telemetry.Record(new FaceTimingSession(null), 200);
    }
    private static void InvalidConfiguration()
    {
        using var telemetry = new FaceDetectionTelemetry(Config(new() { ["APPLICATIONINSIGHTS_CONNECTION_STRING"] = "invalid-do-not-log" }), NullLogger<FaceDetectionTelemetry>.Instance);
        Check(!telemetry.ExportEnabled, "Invalid destination enabled.");
    }
    private static void ExporterFailure()
    {
        using var fixture = new Fixture(throws: true);
        var context = Context();
        new FaceDetectionTimingMiddleware(ctx => { ctx.Response.StatusCode = 409; return Task.CompletedTask; })
            .InvokeAsync(context, fixture.Telemetry).GetAwaiter().GetResult();
        Check(context.Response.StatusCode == 409, "Exporter changed HTTP.");
    }
    private static void CancelledMiddleware()
    {
        using var fixture = new Fixture();
        try { new FaceDetectionTimingMiddleware(ctx => throw new OperationCanceledException()).InvokeAsync(Context(), fixture.Telemetry).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { }
        Check(fixture.Channel.Items.OfType<RequestTelemetry>().Single().ResponseCode == "499", "Cancellation missing.");
        Check(fixture.Channel.Items.OfType<EventTelemetry>().Single().Properties["Outcome"] == "CANCELLED", "Cancellation outcome missing.");
    }
    private static void ResolvesFromDi()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(Config(new()));
        services.AddSingleton<Microsoft.Extensions.Logging.ILogger<FaceDetectionTelemetry>>(NullLogger<FaceDetectionTelemetry>.Instance);
        services.AddSingleton<FaceDetectionTelemetry>();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
        Check(provider.GetRequiredService<FaceDetectionTelemetry>().Enabled, "Telemetry DI failed.");
    }
    private static DefaultHttpContext Context(string path = "/api/rag-turnno/face-detection/identify", string method = "POST")
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        return context;
    }
    private static IConfiguration Config(Dictionary<string, string?> values) => new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private sealed class Fixture : IDisposable
    {
        public CapturingChannel Channel { get; }
        private readonly TelemetryConfiguration _config;
        public FaceDetectionTelemetry Telemetry { get; }
        public Fixture(bool throws = false)
        {
            Channel = new CapturingChannel(throws);
            _config = new TelemetryConfiguration { TelemetryChannel = Channel, ConnectionString = "InstrumentationKey=11111111-1111-1111-1111-111111111111" };
            Telemetry = new FaceDetectionTelemetry(new TelemetryClient(_config), NullLogger<FaceDetectionTelemetry>.Instance);
        }
        public void Dispose() { Telemetry.Dispose(); _config.Dispose(); }
    }
    private sealed class CapturingChannel(bool throws) : ITelemetryChannel
    {
        public List<ITelemetry> Items { get; } = new();
        public bool? DeveloperMode { get; set; }
        public string EndpointAddress { get; set; } = "";
        public void Send(ITelemetry item) { if (throws) throw new InvalidOperationException("do-not-log"); Items.Add(item); }
        public void Flush() { }
        public void Dispose() { }
    }
}
