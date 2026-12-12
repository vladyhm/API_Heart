using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Microsoft.ApplicationInsights;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;

namespace Mantarraya.Auth.Api.Services;

public enum FaceTimingStage
{
    ImageValidation, Configuration, Detect, Identify, PersonLookup,
    SqlCooldown, SqlRegister, SqlConnectionConfiguration, SqlOpen, SqlExecuteCooldown, SqlExecuteRegister
}

public sealed record FaceStageTiming(FaceTimingStage Stage, DateTimeOffset StartedAt, TimeSpan Duration, string Result);

// Contexto exclusivo de la petición: no guarda imagen, identidad ni configuración.
public sealed class FaceTimingSession
{
    public string TraceId { get; } = Guid.NewGuid().ToString("N");
    public string RequestId { get; } = Guid.NewGuid().ToString("N")[..16];
    public string? AttemptId { get; }
    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;
    public Stopwatch Clock { get; } = Stopwatch.StartNew();
    public ConcurrentQueue<FaceStageTiming> Stages { get; } = new();
    public string Outcome { get; internal set; } = "HTTP_RESULT";
    public int CacheHits;
    public int CacheMisses;

    public FaceTimingSession(string? attemptId) => AttemptId = NormalizeId(attemptId);
    public static string? NormalizeId(string? value) =>
        value?.Length == 32 && Guid.TryParseExact(value, "N", out var id) && id != Guid.Empty
            ? id.ToString("N") : null;
}

public static class FaceDetectionTiming
{
    private static readonly AsyncLocal<FaceTimingSession?> Ambient = new();
    public static FaceTimingSession? Current => Ambient.Value;

    public static IDisposable Begin(FaceTimingSession session)
    {
        var previous = Ambient.Value;
        Ambient.Value = session;
        return new RestoreScope(() => Ambient.Value = previous);
    }

    public static async Task<T> MeasureAsync<T>(FaceTimingStage stage, Func<Task<T>> operation)
    {
        var session = Current;
        if (session is null) return await operation();
        var startedAt = DateTimeOffset.UtcNow;
        var clock = Stopwatch.StartNew();
        var result = "COMPLETED";
        try { return await operation(); }
        catch (OperationCanceledException) { result = "CANCELLED"; throw; }
        catch { result = "FAILED"; throw; }
        finally { session.Stages.Enqueue(new(stage, startedAt, clock.Elapsed, result)); }
    }

    public static void CacheRead(bool hit)
    {
        if (Current is not { } session) return;
        if (hit) Interlocked.Increment(ref session.CacheHits);
        else Interlocked.Increment(ref session.CacheMisses);
    }

    public static void Outcome(string outcome)
    {
        if (Current is not { } session) return;
        session.Outcome = outcome is "IDENTIFIED" or "COOLDOWN" or "NOT_IDENTIFIED" or "NOT_ENROLLED"
            or "BLOCKED" or "CANCELLED" or "FAILED" ? outcome : "HTTP_RESULT";
    }

    private sealed class RestoreScope(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }
}

// SDK core manual: deliberadamente NO registra módulos de auto-recopilación global.
public sealed class FaceDetectionTelemetry : IDisposable
{
    private readonly ILogger<FaceDetectionTelemetry> _logger;
    private readonly TelemetryConfiguration? _configuration;
    private readonly TelemetryClient? _client;
    public bool Enabled { get; }
    public bool ExportEnabled => _client is not null;

    public FaceDetectionTelemetry(IConfiguration configuration, ILogger<FaceDetectionTelemetry> logger)
    {
        _logger = logger;
        Enabled = !bool.TryParse(configuration["TurnnoFaceTelemetry:Enabled"], out var enabled) || enabled;
        var connection = configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"];
        if (!Enabled || string.IsNullOrWhiteSpace(connection)) return;
        try
        {
            _configuration = TelemetryConfiguration.CreateDefault();
            _configuration.TelemetryInitializers.Clear();
            _configuration.ConnectionString = connection;
            _client = new TelemetryClient(_configuration);
        }
        catch
        {
            _configuration?.Dispose();
            _logger.LogWarning("Turnno face timing: invalid telemetry configuration; local diagnostics only.");
        }
    }

    // Constructor para pruebas con canal en memoria; nunca usa credenciales reales.
    public FaceDetectionTelemetry(TelemetryClient client, ILogger<FaceDetectionTelemetry> logger)
    {
        _client = client;
        _logger = logger;
        Enabled = true;
    }

    public void Record(FaceTimingSession session, int statusCode)
    {
        if (!Enabled) return;
        try
        {
            var duration = session.Clock.Elapsed;
            _logger.LogInformation("Turnno face timing TraceId={TraceId} AttemptId={AttemptId} Stage=ApiTotal DurationMs={DurationMs} Outcome={Outcome} HttpStatus={HttpStatus} CacheHits={CacheHits} CacheMisses={CacheMisses}",
                session.TraceId, session.AttemptId, duration.TotalMilliseconds, session.Outcome, statusCode, session.CacheHits, session.CacheMisses);
            var request = new RequestTelemetry("POST face-detection/identify", session.StartedAt, duration,
                statusCode.ToString(CultureInfo.InvariantCulture), statusCode is >= 200 and < 400)
            { Id = session.RequestId };
            SetContext(request, session);
            request.Properties["Outcome"] = session.Outcome;
            _client?.TrackRequest(request);
            var summary = new EventTelemetry("Turnno.FaceIdentification");
            SetContext(summary, session);
            summary.Properties["Outcome"] = session.Outcome;
            summary.Properties["HttpStatus"] = statusCode.ToString(CultureInfo.InvariantCulture);
            summary.Metrics["ApiTotalMs"] = duration.TotalMilliseconds;
            summary.Metrics["CacheHits"] = session.CacheHits;
            summary.Metrics["CacheMisses"] = session.CacheMisses;
            foreach (var stage in session.Stages)
            {
                var name = stage.Stage.ToString();
                _logger.LogInformation("Turnno face timing TraceId={TraceId} Stage={Stage} DurationMs={DurationMs} Result={Result}",
                    session.TraceId, name, stage.Duration.TotalMilliseconds, stage.Result);
                // Las etapas detalle SQL están contenidas en SqlCooldown/SqlRegister.
                var detail = stage.Stage is FaceTimingStage.SqlOpen or FaceTimingStage.SqlConnectionConfiguration
                    or FaceTimingStage.SqlExecuteCooldown or FaceTimingStage.SqlExecuteRegister;
                var dependency = new DependencyTelemetry
                {
                    Name = name, Type = "Turnno.FaceStage", Timestamp = stage.StartedAt,
                    Duration = stage.Duration, Success = stage.Result == "COMPLETED", ResultCode = stage.Result,
                    Id = Guid.NewGuid().ToString("N")[..16]
                };
                SetContext(dependency, session);
                dependency.Context.Operation.ParentId = session.RequestId;
                dependency.Properties["Stage"] = name;
                dependency.Properties["Level"] = detail ? "detail" : "stage";
                _client?.TrackDependency(dependency);
                summary.Metrics.TryGetValue(name + "Ms", out var previous);
                summary.Metrics[name + "Ms"] = previous + stage.Duration.TotalMilliseconds;
            }
            _client?.TrackEvent(summary);
        }
        catch
        {
            // Un fallo de observabilidad nunca modifica identificación/asistencia.
        }
    }

    private static void SetContext(Microsoft.ApplicationInsights.Channel.ITelemetry item, FaceTimingSession session)
    {
        item.Context.Operation.Id = session.TraceId;
        item.Context.Operation.Name = "Turnno.FaceIdentification";
        item.Context.Cloud.RoleName = "TurnnoFaceApi";
        item.Context.GlobalProperties["Feature"] = "SPEC006";
        if (session.AttemptId is not null) item.Context.GlobalProperties["AttemptId"] = session.AttemptId;
    }

    public void Dispose() => _configuration?.Dispose();
}

public sealed class FaceDetectionTimingMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, FaceDetectionTelemetry telemetry)
    {
        if (!telemetry.Enabled || !HttpMethods.IsPost(context.Request.Method) ||
            !string.Equals(context.Request.Path.Value?.TrimEnd('/'), "/api/rag-turnno/face-detection/identify", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }
        var session = new FaceTimingSession(context.Request.Headers["X-Turnno-Face-Attempt-Id"].ToString());
        using var scope = FaceDetectionTiming.Begin(session);
        context.Response.Headers["X-Turnno-Face-Trace-Id"] = session.TraceId;
        int? failureStatus = null;
        try { await next(context); }
        catch (OperationCanceledException) { session.Outcome = "CANCELLED"; failureStatus = 499; throw; }
        catch { session.Outcome = "FAILED"; failureStatus = 500; throw; }
        finally { telemetry.Record(session, failureStatus ?? context.Response.StatusCode); }
    }
}
