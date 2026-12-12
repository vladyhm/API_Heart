using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Http;

internal static class Spec012TestFixtures
{
    internal const string ValidationPath = "/api/turnno/kiosk-devices/validation";
    internal const string RegistrationPath = "/api/turnno/kiosk-devices/preregistrations";
    internal static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    // No WebApplication, configuración de disco, sockets, SqlConnection ni proveedor de secretos.
    internal static int Run()
    {
        var tests = Spec012SecurityTests.All.Concat(Spec012ValidationTests.All)
            .Concat(Spec012PreRegistrationTests.All)
            .Concat(Spec012AdministrationTests.All)
            .Concat(Spec012NotificationTests.All)
            .Concat(TurnnoDeviceRequestSignatureValidatorTests.All.Select(t => ("Spec012 regresión " + t.Name, t.Test))).ToArray();
        if (tests.Length == 0) return 2;
        var failed = 0;
        foreach (var (name, test) in tests)
        {
            try { test(); Console.WriteLine($"PASS {name}"); }
            catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex.GetType().Name}"); }
        }
        Console.WriteLine($"Spec012: executed={tests.Length}, passed={tests.Length - failed}, failed={failed}; in-memory only");
        return failed == 0 ? 0 : 1;
    }

    internal sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = new(2026, 10, 18, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    internal sealed class Identity : IDisposable
    {
        internal readonly ECDsa Key;
        internal Identity(ECCurve? curve = null) => Key = ECDsa.Create(curve ?? ECCurve.NamedCurves.nistP256);
        internal readonly string AndroidId = "0123456789abcdef";
        internal readonly string KeyId = Guid.NewGuid().ToString("D");
        internal byte[] PublicKey => Key.ExportSubjectPublicKeyInfo();
        internal string Fingerprint => Convert.ToHexString(SHA256.HashData(PublicKey)).ToLowerInvariant();
        internal byte[] Body => JsonSerializer.SerializeToUtf8Bytes(new
        {
            androidId = AndroidId, deviceKeyId = KeyId,
            publicKeyBase64 = Convert.ToBase64String(PublicKey), keyFingerprintSha256 = Fingerprint
        });
        internal DefaultHttpContext Context(Clock clock, byte[]? body = null, string? path = null,
            string? nonce = null, DateTimeOffset? signedAt = null)
        {
            var bytes = body ?? Body;
            var time = signedAt ?? clock.Now;
            var nonceValue = nonce ?? Guid.NewGuid().ToString("D");
            var route = path ?? ValidationPath;
            var canonical = TurnnoDeviceRequestSignatureValidator.CanonicalPayload("POST", route,
                Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), nonceValue, time);
            var context = new DefaultHttpContext();
            context.Request.Method = "POST";
            context.Request.Path = route;
            context.Request.ContentType = "application/json";
            context.Request.ContentLength = bytes.Length;
            context.Request.Body = new MemoryStream(bytes);
            context.Response.Body = new MemoryStream();
            context.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
            context.User = Member();
            context.Request.Headers[TurnnoDeviceRequestSignatureValidator.DeviceKeyIdHeader] = KeyId;
            context.Request.Headers[TurnnoDeviceRequestSignatureValidator.NonceHeader] = nonceValue;
            context.Request.Headers[TurnnoDeviceRequestSignatureValidator.TimeHeader] = time.ToString("O", CultureInfo.InvariantCulture);
            context.Request.Headers[TurnnoDeviceRequestSignatureValidator.SignatureHeader] = Convert.ToBase64String(
                Key.SignData(Encoding.UTF8.GetBytes(canonical), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
            return context;
        }
        public void Dispose() => Key.Dispose();
    }

    internal static ClaimsPrincipal Member(string code = "TURNNO", string role = "ADMIN") => new(new ClaimsIdentity(
    [new Claim("applicationId", "9CEDF724-D6FE-F011-832E-0022487BBE5D"), new Claim("applicationCode", code),
        new Claim(ClaimTypes.NameIdentifier, "00000000-0000-0000-0000-000000000012"), new Claim(ClaimTypes.Role, role)], "Synthetic"));

    internal sealed class Protection : IKioskDeviceProtectionRepository
    {
        internal int Calls;
        internal bool Throw;
        internal string Outcome = "ACCEPTED";
        internal readonly HashSet<string> Nonces = [];
        public Task<KioskDeviceProtectionResult> ProtectAsync(string fingerprint, byte[] nonceHash,
            DateTimeOffset signedAt, string operation, CancellationToken cancellationToken)
        {
            Calls++;
            if (Throw) throw new InvalidOperationException("diagnóstico sintético que no debe salir al cliente");
            var outcome = Outcome == "ACCEPTED" && !Nonces.Add(fingerprint + Convert.ToHexString(nonceHash)) ? "REPLAY" : Outcome;
            return Task.FromResult(new KioskDeviceProtectionResult(outcome, outcome == "THROTTLED" ? 30 : null));
        }
    }
    internal sealed class Devices : IKioskDeviceAuthorizationRepository
    {
        internal int Calls;
        internal bool Throw;
        internal KioskDeviceAuthorizationState? State;
        public Task<KioskDeviceAuthorizationState?> GetStateAsync(string androidId, string keyId, string fingerprint, CancellationToken ct)
        {
            Calls++;
            if (Throw) throw new InvalidOperationException("diagnóstico sintético privado");
            return Task.FromResult(State);
        }
    }
}
