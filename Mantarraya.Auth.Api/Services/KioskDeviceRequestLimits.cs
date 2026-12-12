using System.Security.Claims;
using Mantarraya.Auth.Api.Models.Turnno;

namespace Mantarraya.Auth.Api.Services;

// Topología aprobada: una instancia. No confía en headers forwarded ni pretende durabilidad SQL.
public sealed class KioskDeviceRequestLimits(TimeProvider clock)
{
    private sealed class Window { public long Minute; public int Count; public int Active; }
    private readonly Dictionary<string, Window> _windows = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private int _activeDeviceRequests;

    public KioskDeviceLimitLease Acquire(HttpContext context, bool admin)
    {
        var minute = clock.GetUtcNow().ToUnixTimeSeconds() / 60;
        var subjects = context.User.FindAll(ClaimTypes.NameIdentifier).Concat(context.User.FindAll("sub")).Select(c => c.Value).Distinct().ToArray();
        if (admin && (context.User.Identity?.IsAuthenticated != true || subjects.Length != 1 || !Guid.TryParse(subjects[0], out _)))
            return new(false, 60, null);
        var partition = admin ? "admin:" + subjects[0] : "ip:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        lock (_gate)
        {
            // Cardinalidad acotada incluso bajo IPs distintas; no almacenar IP en SQL ni logs.
            if (_windows.Count >= 10000)
                foreach (var key in _windows.Where(p => p.Value.Minute < minute - 1 && p.Value.Active == 0).Select(p => p.Key).ToArray()) _windows.Remove(key);
            if (!_windows.TryGetValue(partition, out var window))
            {
                if (_windows.Count >= 10000) return new(false, 60, null);
                window = new Window { Minute = minute }; _windows.Add(partition, window);
            }
            if (window.Minute != minute) { window.Minute = minute; window.Count = 0; }
            var retryAfter = (int)(60 - clock.GetUtcNow().ToUnixTimeSeconds() % 60);
            if (window.Count >= (admin ? 60 : 20)) return new(false, retryAfter, null);
            window.Count++;
            if (admin ? window.Active >= 4 : _activeDeviceRequests >= 16) return new(false, 1, null);
            window.Active++;
            if (!admin) _activeDeviceRequests++;
            return new(true, 0, () => { lock (_gate) { window.Active--; if (!admin) _activeDeviceRequests--; } });
        }
    }
}

public sealed class KioskDeviceLimitLease(bool acquired, int retryAfter, Action? release) : IDisposable
{
    private Action? _release = release;
    public bool IsAcquired { get; } = acquired;
    public int RetryAfterSeconds { get; } = retryAfter;
    public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
}

public sealed class KioskDeviceRequestLimitsMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, KioskDeviceRequestLimits limits)
    {
        if (!context.Request.Path.StartsWithSegments(KioskDeviceProofValidator.Root, StringComparison.OrdinalIgnoreCase))
        { await next(context); return; }
        context.Response.Headers.CacheControl = "no-store";
        var device = HttpMethods.IsPost(context.Request.Method) &&
            (context.Request.Path.Equals(KioskDeviceProofValidator.Root + "/validation", StringComparison.OrdinalIgnoreCase) ||
             context.Request.Path.Equals(KioskDeviceProofValidator.Root + "/preregistrations", StringComparison.OrdinalIgnoreCase));
        var admin = !device;
        // El middleware de autenticación ya verificó el bearer. Los anónimos administrativos llegan a autorización.
        if (admin && context.User.Identity?.IsAuthenticated != true) { await next(context); return; }
        using var lease = limits.Acquire(context, admin);
        if (!lease.IsAcquired)
        {
            context.Response.StatusCode = 429;
            context.Response.Headers.RetryAfter = lease.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            await context.Response.WriteAsJsonAsync(new KioskDeviceApiError("SERVICE", "THROTTLED", lease.RetryAfterSeconds), context.RequestAborted);
            return;
        }
        if (device)
        {
            if (context.Request.Headers.ContainsKey("Content-Encoding") ||
                !string.Equals(context.Request.ContentType?.Split(';')[0].Trim(), "application/json", StringComparison.OrdinalIgnoreCase))
            { await Reject(context, 400, "INVALID_CONTENT_TYPE"); return; }
            var body = await KioskDeviceRequestBody.ReadAsync(context.Request, context.RequestAborted);
            if (body is null) { await Reject(context, 413, "BODY_TOO_LARGE"); return; }
            var previous = context.Request.Body;
            await using var buffered = new MemoryStream(body);
            context.Request.Body = buffered;
            try { await next(context); }
            finally { context.Request.Body = previous; }
        }
        else await next(context);
    }
    private static async Task Reject(HttpContext context, int status, string reason)
    {
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(new KioskDeviceApiError("INPUT", reason), context.RequestAborted);
    }
}

public static class KioskDeviceRequestBody
{
    public static async Task<byte[]?> ReadAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength > 4096) return null;
        var bytes = new byte[4097]; var used = 0;
        while (used < bytes.Length)
        {
            var read = await request.Body.ReadAsync(bytes.AsMemory(used), ct);
            if (read == 0) return bytes.AsSpan(0, used).ToArray();
            used += read;
        }
        return null;
    }
}
