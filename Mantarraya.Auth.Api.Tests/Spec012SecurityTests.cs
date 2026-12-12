using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using System.IdentityModel.Tokens.Jwt;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.Extensions.Configuration;
using Mantarraya.Auth.Api.Controllers;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using static Spec012TestFixtures;

internal static class Spec012SecurityTests
{
    internal static IEnumerable<(string Name, Action Test)> All =>
    [
        ("Spec012 guarda SysAdmin precede cualquier dependencia y escritura", PublicRoleGuard),
        ("Spec012 proof liga bytes exactos ruta y todos los campos", BodyBinding),
        ("Spec012 proof rechaza clave privada curva y headers ambiguos", MalformedProof),
        ("Spec012 vigencia exacta y separación criptográfica de rutas", WindowAndRoutes),
        ("Spec012 límites IP concurrencia y forwarded no confiable", Limits),
        ("Spec012 límites de administrador por subject y concurrencia", AdminLimits),
        ("Spec012 transporte limita cuerpo declarado y streaming antes de crypto", Transport),
        ("Spec012 P256 DER completo y firma de64 bytes obligatorios", KeyFormats),
        ("Spec012 JWT rechaza emisor audiencia firma y expiración incorrectos", BearerValidation),
        ("Spec012 rechazo previo al controller conserva categoría USER_ACCESS", AuthorizationErrors),
        ("Spec012 guarda conserva continuación de registro de roles anteriores", PreviousRole)
    ];
    private static void PublicRoleGuard()
    {
        foreach (var role in new[] { "SysAdmin", " sysadmin ", "SYSADMIN", "\tSysAdmin\r\n" })
        {
            // Dependencias nulas: cualquier hashing, repositorio, email o push haría fallar la prueba.
            var controller = new AuthController(null!, null!, null!, null!, null!, null!, null!);
            var result = controller.Register(new("synthetic", "synthetic@example.invalid", "synthetic", role,
                "INVALID_APP", null, null, null)).GetAwaiter().GetResult() as ObjectResult;
            Check(result?.StatusCode == 403 && result.Value?.ToString()?.Contains("ROLE_NOT_PUBLICLY_ASSIGNABLE") == true,
                "Debe rechazar privilegio antes de usar dependencias.");
        }
    }
    private static void BodyBinding()
    {
        using var identity = new Identity(); var clock = new Clock(); var proof = new KioskDeviceProofValidator(clock);
        var body = identity.Body; var context = identity.Context(clock, body);
        Check(proof.Validate(context.Request, body).Success, "Firma candidata válida rechazada.");
        Check(!proof.Validate(context.Request, Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(body) + " ")).Success, "Reserialización aceptada.");
        foreach (var field in new[] { "androidId", "deviceKeyId", "keyFingerprintSha256", "publicKeyBase64" })
        {
            var changed = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(body).Replace('"' + field + '"', '"' + field + "Changed\""));
            Check(!proof.Validate(context.Request, changed).Success, "Campo alterado aceptado.");
        }
    }
    private static void MalformedProof()
    {
        using var id = new Identity(); var clock = new Clock(); var proof = new KioskDeviceProofValidator(clock);
        var body = id.Body; var context = id.Context(clock, body);
        context.Request.Headers.Append(TurnnoDeviceRequestSignatureValidator.NonceHeader, Guid.NewGuid().ToString());
        Check(!proof.Validate(context.Request, body).Success, "Header múltiple aceptado.");
        foreach (var suffix in new[] { ",\"privateKey\":\"forbidden\"}", ",\"androidId\":\"0123456789abcdef\"}" })
        {
            var changed = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(body)[..^1] + suffix);
            Check(!proof.Validate(id.Context(clock, changed).Request, changed).Success, "Campo extra/duplicado aceptado.");
        }
        context = id.Context(clock); context.Request.Headers[TurnnoDeviceRequestSignatureValidator.SignatureHeader] = "invalid-base64";
        Check(!proof.Validate(context.Request, body).Success, "Firma malformada aceptada.");
    }
    private static void WindowAndRoutes()
    {
        using var id = new Identity(); var clock = new Clock(); var proof = new KioskDeviceProofValidator(clock);
        foreach (var minutes in new[] { -5, 5 })
            Check(proof.Validate(id.Context(clock, signedAt: clock.Now.AddMinutes(minutes)).Request, id.Body).Success, "Frontera válida rechazada.");
        Check(proof.Validate(id.Context(clock, signedAt: clock.Now.AddMinutes(-5).AddTicks(-1)).Request, id.Body).Reason == "DEVICE_PROOF_EXPIRED", "Ventana abierta.");
        var context = id.Context(clock, path: RegistrationPath); context.Request.Path = ValidationPath;
        Check(!proof.Validate(context.Request, id.Body).Success, "Prueba trasladada entre rutas.");
        context = id.Context(clock); context.Request.QueryString = new QueryString("?x=1");
        Check(!proof.Validate(context.Request, id.Body).Success, "Query sin firmar admitida.");
    }
    private static void Limits()
    {
        var clock = new Clock(); var limits = new KioskDeviceRequestLimits(clock); using var id = new Identity();
        var context = id.Context(clock);
        for (var n = 0; n < 20; n++) { using var lease = limits.Acquire(context, false); Check(lease.IsAcquired, "Cuota prematura."); }
        context.Request.Headers["X-Forwarded-For"] = "192.0.2.12";
        using (var exhausted = limits.Acquire(context, false)) Check(!exhausted.IsAcquired, "Forwarded evade cuota.");
        clock.Now = clock.Now.AddMinutes(1);
        var leases = Enumerable.Range(0, 16).Select(_ => limits.Acquire(context, false)).ToArray();
        using (var queued = limits.Acquire(context, false)) Check(!queued.IsAcquired, "Concurrencia sin límite.");
        foreach (var lease in leases) lease.Dispose();
        using var recovered = limits.Acquire(context, false); Check(recovered.IsAcquired, "Lease no liberado.");
    }
    private static void AdminLimits()
    {
        var limits = new KioskDeviceRequestLimits(new Clock()); using var id = new Identity(); var context = id.Context(new Clock());
        var leases = Enumerable.Range(0, 4).Select(_ => limits.Acquire(context, true)).ToArray();
        using (var denied = limits.Acquire(context, true)) Check(!denied.IsAcquired, "Más de4 por subject.");
        foreach (var lease in leases) lease.Dispose();
        for (var n = 5; n < 60; n++) { using var lease = limits.Acquire(context, true); Check(lease.IsAcquired, "Cuota admin prematura."); }
        using var end = limits.Acquire(context, true); Check(!end.IsAcquired, "Más de60 por subject.");
    }
    private static void Transport()
    {
        foreach (var declared in new long?[] { 4097, null })
        {
            var called = false;
            var middleware = new KioskDeviceRequestLimitsMiddleware(_ => { called = true; return Task.CompletedTask; });
            using var id = new Identity(); var clock = new Clock(); var context = id.Context(clock, new byte[4097]);
            context.Request.ContentLength = declared;
            middleware.InvokeAsync(context, new KioskDeviceRequestLimits(clock)).GetAwaiter().GetResult();
            Check(context.Response.StatusCode == 413 && !called, "Body excedido alcanzó controlador.");
        }
    }

    private static void KeyFormats()
    {
        var clock = new Clock(); var proof = new KioskDeviceProofValidator(clock);
        using var wrongCurve = new Identity(ECCurve.NamedCurves.nistP384);
        Check(!proof.Validate(wrongCurve.Context(clock).Request, wrongCurve.Body).Success, "Curva no permitida.");
        using var id = new Identity();
        var trailing = id.PublicKey.Concat(new byte[] { 0 }).ToArray();
        var body = JsonSerializer.SerializeToUtf8Bytes(new { androidId=id.AndroidId, deviceKeyId=id.KeyId,
            publicKeyBase64=Convert.ToBase64String(trailing), keyFingerprintSha256=Convert.ToHexString(SHA256.HashData(trailing)).ToLowerInvariant() });
        Check(!proof.Validate(id.Context(clock, body).Request, body).Success, "DER con bytes sobrantes aceptado.");
        foreach (var size in new[] { 63, 65 })
        {
            var context = id.Context(clock); context.Request.Headers[TurnnoDeviceRequestSignatureValidator.SignatureHeader] = Convert.ToBase64String(new byte[size]);
            Check(!proof.Validate(context.Request, id.Body).Success, "Firma de longitud no permitida.");
        }
    }

    private static void BearerValidation()
    {
        var key = new SymmetricSecurityKey(SHA256.HashData(Encoding.UTF8.GetBytes("spec012-synthetic-in-memory-only")));
        var handler = new JwtSecurityTokenHandler();
        var parameters = new TokenValidationParameters { ValidateIssuer=true,ValidIssuer="synthetic-issuer",ValidateAudience=true,
            ValidAudience="synthetic-audience",ValidateIssuerSigningKey=true,IssuerSigningKey=key,ValidateLifetime=true,ClockSkew=TimeSpan.Zero };
        foreach (var variant in new[] { "valid", "issuer", "audience", "signature", "expired" })
        {
            var signingKey = variant == "signature" ? new SymmetricSecurityKey(new byte[32]) : key;
            var token = handler.WriteToken(new JwtSecurityToken(variant == "issuer" ? "wrong" : "synthetic-issuer",
                variant == "audience" ? "wrong" : "synthetic-audience", expires:DateTime.UtcNow.AddMinutes(variant == "expired" ? -1 : 1),
                signingCredentials:new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256)));
            var valid = true;
            try { handler.ValidateToken(token, parameters, out _); }
            catch (SecurityTokenException) { valid = false; }
            Check(valid == (variant == "valid"), "Bearer inválido aceptado.");
        }
        Check(!RagTurnnoAccessPolicy.Allows(Member(role:"GUEST")), "GUEST admitido.");
        var duplicate = Member(); ((System.Security.Claims.ClaimsIdentity)duplicate.Identity!).AddClaim(new("applicationCode","OTHER"));
        Check(!RagTurnnoAccessPolicy.Allows(duplicate), "Ámbito ambiguo admitido.");
        var multipleIdentities = new System.Security.Claims.ClaimsPrincipal(new[] {
            new System.Security.Claims.ClaimsIdentity(), Member().Identities.Single() });
        Check(RagTurnnoAccessPolicy.Allows(multipleIdentities), "Se alteró RequireAuthenticatedUser para identidades existentes.");
    }

    private static void AuthorizationErrors()
    {
        foreach (var forbidden in new[] { false, true })
        {
            using var id = new Identity(); var context = id.Context(new Clock()); var called = false;
            var policy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
            new KioskDeviceAuthorizationResultHandler().HandleAsync(_ => { called=true;return Task.CompletedTask; },context,policy,
                forbidden ? PolicyAuthorizationResult.Forbid() : PolicyAuthorizationResult.Challenge()).GetAwaiter().GetResult();
            Check(!called && context.Response.StatusCode == (forbidden ? 403 : 401), "Rechazo no aplicado.");
            context.Response.Body.Position=0;
            Check(new StreamReader(context.Response.Body).ReadToEnd().Contains("USER_ACCESS"), "Rechazo de usuario ambiguo.");
        }
    }

    private sealed class ReadOnlyAuth : Mantarraya.Auth.Api.Data.AuthRepository
    {
        internal int Reads;
        internal ReadOnlyAuth() : base(new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string,string?> { ["Auth:ApplicationId"]="00000000-0000-0000-0000-000000000012" }).Build()) { }
        public override Task<Guid?> ResolveApplicationIdAsync(string applicationCode) { Reads++; return Task.FromResult<Guid?>(null); }
    }
    private static void PreviousRole()
    {
        var repo = new ReadOnlyAuth();
        var controller = new AuthController(repo, new PasswordHasher(), null!, null!, null!, null!, null!);
        var result = controller.Register(new("synthetic","synthetic@example.invalid","synthetic","ADMIN","UNKNOWN",null,null,null)).GetAwaiter().GetResult();
        Check(result is BadRequestObjectResult && repo.Reads==1, "Guarda cambió flujo de rol anterior.");
    }
}
