using System.Security.Cryptography;
using System.Text;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;

// Preparación sintética de T009: ejercita el validador existente, no el endpoint futuro.
internal static class FaceAccessSignedContractTests
{
    private const string Path = "/api/rag-turnno/face-detection/identify-signed";
    private const string Device = "a1b2c3d4e5f60708";
    private const string Attempt = "5f466e07-5e23-4f74-b233-99bdfe788a48";
    private static readonly DateTimeOffset Now = new(2026, 10, 19, 12, 0, 0, TimeSpan.Zero);

    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("Spec013 signed photo accepts matching image attempt device and budget", AcceptsMatchingEnvelope),
        ("Spec013 signed photo rejects changed image attempt or budget", RejectsModifiedEnvelope),
        ("Spec013 signed photo rejects crossed device and replay", RejectsCrossedDeviceAndReplay),
        ("Spec013 signed retry needs a fresh nonce and signature", FreshNonceForSameAttempt)
    ];

    private static void AcceptsMatchingEnvelope()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var validator = Validator(key);
        var digest = Digest(Attempt, Device, [1, 2, 3], 30000);
        var proof = Sign(key, digest, "synthetic-1");
        Check(Validate(validator, proof, digest, Device).IsValid, "Valid signed envelope was rejected.");
    }

    private static void RejectsModifiedEnvelope()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var original = Digest(Attempt, Device, [1, 2, 3], 30000);
        var changedDigests = new[]
        {
            Digest(Attempt, Device, [1, 2, 4], 30000),
            Digest("b43701e6-465a-40cc-8a81-376bb52a4518", Device, [1, 2, 3], 30000),
            Digest(Attempt, Device, [1, 2, 3], 29999)
        };
        for (var i = 0; i < changedDigests.Length; i++)
        {
            var nonce = $"synthetic-change-{i}";
            var proof = Sign(key, original, nonce);
            Check(!Validate(Validator(key), proof, changedDigests[i], Device).IsValid,
                "Modified envelope was accepted with the original signature.");
        }
    }

    private static void RejectsCrossedDeviceAndReplay()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var digest = Digest(Attempt, Device, [1, 2, 3], 30000);
        var wrongDevice = "1234567890abcdef";
        Check(!Validate(Validator(key), Sign(key, digest, "synthetic-device"), digest, wrongDevice).IsValid,
            "Signature was accepted for a different device.");
        var validator = Validator(key);
        var proof = Sign(key, digest, "synthetic-replay");
        Check(Validate(validator, proof, digest, Device).IsValid, "First use was rejected.");
        Check(!Validate(validator, proof, digest, Device).IsValid, "Repeated nonce was accepted.");
    }

    private static void FreshNonceForSameAttempt()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var validator = Validator(key);
        var digest = Digest(Attempt, Device, [1, 2, 3], 30000);
        var first = Sign(key, digest, "synthetic-first");
        Check(Validate(validator, first, digest, Device).IsValid, "First nonce was rejected.");
        Check(!Validate(validator, first, digest, Device).IsValid, "Replayed nonce was accepted.");
        var fresh = Sign(key, digest, "synthetic-fresh");
        Check(Validate(validator, fresh, digest, Device).IsValid, "Fresh nonce for the same attempt was rejected.");
    }

    private static string Digest(string attempt, string device, byte[] image, int budget)
    {
        var imageHash = Convert.ToHexString(SHA256.HashData(image)).ToLowerInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{attempt}\n{device.ToLowerInvariant()}\n{imageHash}\n{budget}"))).ToLowerInvariant();
    }

    private static Dictionary<string, string?> Sign(ECDsa key, string digest, string nonce)
    {
        var payload = TurnnoDeviceRequestSignatureValidator.CanonicalPayload("POST", Path, digest, nonce, Now);
        var signature = Convert.ToBase64String(key.SignData(Encoding.UTF8.GetBytes(payload), HashAlgorithmName.SHA256));
        return new(StringComparer.OrdinalIgnoreCase)
        {
            [TurnnoDeviceRequestSignatureValidator.DeviceKeyIdHeader] = "synthetic-key",
            [TurnnoDeviceRequestSignatureValidator.NonceHeader] = nonce,
            [TurnnoDeviceRequestSignatureValidator.TimeHeader] = Now.ToString("O"),
            [TurnnoDeviceRequestSignatureValidator.SignatureHeader] = signature
        };
    }

    private static TurnnoDeviceRequestSignatureValidator Validator(ECDsa key) => new(
        new Devices(new KioskDeviceRecord(1, Device, "synthetic-key", key.ExportSubjectPublicKeyInfo(),
            "synthetic-fingerprint", "Synthetic kiosk", "ENTRY", "ACTIVE", Now.UtcDateTime, null, null)), () => Now);

    private static DeviceRequestSignatureValidation Validate(TurnnoDeviceRequestSignatureValidator validator,
        Dictionary<string, string?> headers, string digest, string device) =>
        validator.ValidateAsync(headers, "POST", Path, digest, device, CancellationToken.None).GetAwaiter().GetResult();

    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    private sealed class Devices(KioskDeviceRecord device) : ITurnnoKioskDeviceRepository
    {
        public Task<KioskDeviceRecord?> GetActiveByKeyIdAsync(string deviceKeyId, CancellationToken cancellationToken) =>
            Task.FromResult<KioskDeviceRecord?>(deviceKeyId == device.DeviceKeyId ? device : null);
    }
}
