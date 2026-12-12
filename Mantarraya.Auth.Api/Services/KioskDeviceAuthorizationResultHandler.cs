using Mantarraya.Auth.Api.Models.Turnno;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace Mantarraya.Auth.Api.Services;

// Mantiene los errores de sesión separados del rechazo del dispositivo, incluso antes del controller.
public sealed class KioskDeviceAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _fallback = new();
    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult result)
    {
        if (!context.Request.Path.StartsWithSegments(KioskDeviceProofValidator.Root, StringComparison.OrdinalIgnoreCase) || result.Succeeded)
        { await _fallback.HandleAsync(next, context, policy, result); return; }
        context.Response.Headers.CacheControl = "no-store";
        context.Response.StatusCode = result.Forbidden ? 403 : 401;
        await context.Response.WriteAsJsonAsync(new KioskDeviceApiError("USER_ACCESS",
            result.Forbidden ? "USER_FORBIDDEN" : "USER_UNAUTHENTICATED"), context.RequestAborted);
    }
}
