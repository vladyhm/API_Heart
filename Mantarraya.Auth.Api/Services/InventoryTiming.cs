using System.Diagnostics;

namespace Mantarraya.Auth.Api.Services;

/// <summary>Duraciones por etapa, sin payloads, identidades ni referencias a imágenes.</summary>
public static class InventoryTiming
{
    public static IDisposable Measure(ILogger logger, string stage) => new Measurement(logger, stage);

    public static async Task<T> RunAsync<T>(ILogger logger, string stage, Func<Task<T>> operation)
    {
        using var timing = Measure(logger, stage);
        return await operation();
    }

    public static string MobileStage(string? action) => action switch
    {
        "reserve" or "confirm" or "uploaded" or "status" or "photo" or "fail"
            or "cleanup-start" or "cleanup-complete" => action,
        _ => "invalid"
    };

    private sealed class Measurement(ILogger logger, string stage) : IDisposable
    {
        private readonly long _startedAt = Stopwatch.GetTimestamp();
        private readonly string? _traceId = Activity.Current?.TraceId.ToString();
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try
            {
                logger.LogInformation(
                    "Inventory timing: Stage={Stage}; ElapsedMs={ElapsedMs}; TraceId={TraceId}",
                    stage, Stopwatch.GetElapsedTime(_startedAt).TotalMilliseconds, _traceId);
            }
            catch
            {
                // Un fallo del proveedor de logs no debe alterar el resultado del inventario.
            }
        }
    }
}
