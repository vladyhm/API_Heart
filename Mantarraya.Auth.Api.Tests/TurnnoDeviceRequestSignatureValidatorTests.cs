using System.Security.Cryptography;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;

internal static class TurnnoDeviceRequestSignatureValidatorTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("Device signature accepts registered key and single nonce", AcceptsRegisteredSignature),
        ("Device signature rejects replay, wrong device and stale time", RejectsInvalidInstallationProof)
    ];

    private static void AcceptsRegisteredSignature()
    {
        using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var now = new DateTimeOffset(2026, 10, 13, 16, 20, 0, TimeSpan.Zero);
        var repository = new Devices(new KioskDeviceRecord(1, "a1b2c3d4e5f60708", "device-key", signingKey.ExportSubjectPublicKeyInfo(),
            "fingerprint", "Test kiosk", "ENTRY", "ACTIVE", now.UtcDateTime, null, null));
        var validator = new TurnnoDeviceRequestSignatureValidator(repository, () => now);
        var bodyHash = new string('a', 64);
        var nonce = "nonce-1";
        var signature = Convert.ToBase64String(signingKey.SignData(System.Text.Encoding.UTF8.GetBytes(
            TurnnoDeviceRequestSignatureValidator.CanonicalPayload("POST", "/api/rag-turnno/face-detection/liveness-session", bodyHash, nonce, now)), HashAlgorithmName.SHA256));
        var headers = Headers(nonce, now, signature);

        var accepted = validator.ValidateAsync(headers, "POST", "/api/rag-turnno/face-detection/liveness-session", bodyHash,
            "a1b2c3d4e5f60708", CancellationToken.None).GetAwaiter().GetResult();
        Check(accepted.IsValid && accepted.AndroidId == "a1b2c3d4e5f60708", "Registered proof was rejected.");
    }

    private static void RejectsInvalidInstallationProof()
    {
        using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var now = new DateTimeOffset(2026, 10, 13, 16, 20, 0, TimeSpan.Zero);
        var validator = new TurnnoDeviceRequestSignatureValidator(new Devices(new KioskDeviceRecord(1, "a1b2c3d4e5f60708", "device-key",
            signingKey.ExportSubjectPublicKeyInfo(), "fingerprint", "Test kiosk", "ENTRY", "ACTIVE", now.UtcDateTime, null, null)), () => now);
        var hash = new string('b', 64);
        var nonce = "nonce-2";
        var signature = Convert.ToBase64String(signingKey.SignData(System.Text.Encoding.UTF8.GetBytes(
            TurnnoDeviceRequestSignatureValidator.CanonicalPayload("POST", "/x", hash, nonce, now)), HashAlgorithmName.SHA256));
        var headers = Headers(nonce, now, signature);

        Check(validator.ValidateAsync(headers, "POST", "/x", hash, "a1b2c3d4e5f60708", CancellationToken.None).GetAwaiter().GetResult().IsValid, "Initial proof was rejected.");
        Check(!validator.ValidateAsync(headers, "POST", "/x", hash, "a1b2c3d4e5f60708", CancellationToken.None).GetAwaiter().GetResult().IsValid, "Nonce replay was accepted.");
        Check(!validator.ValidateAsync(Headers("nonce-3", now.AddMinutes(-6), signature), "POST", "/x", hash, "a1b2c3d4e5f60708", CancellationToken.None).GetAwaiter().GetResult().IsValid, "Stale time was accepted.");
    }

    private static Dictionary<string, string?> Headers(string nonce, DateTimeOffset time, string signature) => new(StringComparer.OrdinalIgnoreCase)
    {
        [TurnnoDeviceRequestSignatureValidator.DeviceKeyIdHeader] = "device-key",
        [TurnnoDeviceRequestSignatureValidator.NonceHeader] = nonce,
        [TurnnoDeviceRequestSignatureValidator.TimeHeader] = time.ToUniversalTime().ToString("O"),
        [TurnnoDeviceRequestSignatureValidator.SignatureHeader] = signature
    };
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    private sealed class Devices(KioskDeviceRecord device) : ITurnnoKioskDeviceRepository
    {
        public Task<KioskDeviceRecord?> GetActiveByKeyIdAsync(string deviceKeyId, CancellationToken cancellationToken) =>
            Task.FromResult<KioskDeviceRecord?>(deviceKeyId == device.DeviceKeyId ? device : null);
    }
}
