using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Mantarraya.Auth.Api.Data;

namespace Mantarraya.Auth.Api.Services;

public sealed record DeviceRequestSignatureValidation(bool IsValid, string? AndroidId, string? Reason)
{
    public static DeviceRequestSignatureValidation Reject(string reason) => new(false, null, reason);
    public static DeviceRequestSignatureValidation Accept(string androidId) => new(true, androidId, null);
}

/** Validates the registered non-exportable Android key, a bounded clock window and a single-use nonce. */
public sealed class TurnnoDeviceRequestSignatureValidator
{
    public const string DeviceKeyIdHeader = "X-Turnno-Device-Key-Id";
    public const string NonceHeader = "X-Turnno-Device-Nonce";
    public const string TimeHeader = "X-Turnno-Device-Time";
    public const string SignatureHeader = "X-Turnno-Device-Signature";

    private static readonly TimeSpan AllowedClockSkew = TimeSpan.FromMinutes(5);
    private readonly ITurnnoKioskDeviceRepository _devices;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _usedNonces = new(StringComparer.Ordinal);
    private readonly Func<DateTimeOffset> _utcNow;

    public TurnnoDeviceRequestSignatureValidator(ITurnnoKioskDeviceRepository devices, Func<DateTimeOffset>? utcNow = null)
    {
        _devices = devices;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public async Task<DeviceRequestSignatureValidation> ValidateAsync(
        IReadOnlyDictionary<string, string?> headers,
        string method,
        string path,
        string bodySha256,
        string expectedAndroidId,
        CancellationToken cancellationToken)
    {
        PruneExpiredNonces();
        if (!TryHeader(headers, DeviceKeyIdHeader, out var keyId) ||
            !TryHeader(headers, NonceHeader, out var nonce) ||
            !TryHeader(headers, TimeHeader, out var timeValue) ||
            !TryHeader(headers, SignatureHeader, out var signatureValue) ||
            !IsCanonicalAndroidId(expectedAndroidId) || !IsSha256(bodySha256) ||
            !DateTimeOffset.TryParseExact(timeValue, "O", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var timestamp) ||
            Math.Abs((_utcNow() - timestamp).TotalMinutes) > AllowedClockSkew.TotalMinutes)
        {
            return DeviceRequestSignatureValidation.Reject("DEVICE_SIGNATURE_INVALID");
        }

        var nonceKey = $"{keyId}:{nonce}";
        if (!_usedNonces.TryAdd(nonceKey, timestamp.Add(AllowedClockSkew)))
            return DeviceRequestSignatureValidation.Reject("DEVICE_NONCE_REPLAYED");

        try
        {
            var device = await _devices.GetActiveByKeyIdAsync(keyId, cancellationToken);
            if (device is null || !string.Equals(device.AndroidId, expectedAndroidId, StringComparison.OrdinalIgnoreCase))
                return DeviceRequestSignatureValidation.Reject("KIOSK_DEVICE_NOT_ACTIVE");

            var signature = Convert.FromBase64String(signatureValue);
            var canonical = CanonicalPayload(method, path, bodySha256, nonce, timestamp);
            return VerifyCanonicalSignature(device.PublicKey, signature, canonical)
                ? DeviceRequestSignatureValidation.Accept(device.AndroidId)
                : DeviceRequestSignatureValidation.Reject("DEVICE_SIGNATURE_INVALID");
        }
        catch (FormatException) { return DeviceRequestSignatureValidation.Reject("DEVICE_SIGNATURE_INVALID"); }
        catch (CryptographicException) { return DeviceRequestSignatureValidation.Reject("DEVICE_SIGNATURE_INVALID"); }
    }

    public static string CanonicalPayload(string method, string path, string bodySha256, string nonce, DateTimeOffset timestamp) =>
        $"{method.Trim().ToUpperInvariant()}\n{path.Trim()}\n{bodySha256.Trim().ToLowerInvariant()}\n{nonce.Trim()}\n{timestamp.ToUniversalTime():O}";

    // Verificación pura compartida. SPEC012 exige DER completo/P-256; el contrato biométrico conserva sus reglas.
    public static bool VerifyCanonicalSignature(byte[] publicKey, byte[] signature, string canonical, bool strictP256 = false)
    {
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(publicKey, out var read);
        if (strictP256 && (read != publicKey.Length || key.KeySize != 256 ||
            key.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7" || signature.Length != 64)) return false;
        return key.VerifyData(Encoding.UTF8.GetBytes(canonical), signature, HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    private void PruneExpiredNonces()
    {
        var now = _utcNow();
        foreach (var pair in _usedNonces.Where(pair => pair.Value <= now))
            _usedNonces.TryRemove(pair.Key, out _);
    }

    private static bool TryHeader(IReadOnlyDictionary<string, string?> headers, string name, out string value)
    {
        value = string.Empty;
        if (!headers.TryGetValue(name, out var candidate) || string.IsNullOrWhiteSpace(candidate)) return false;
        value = candidate.Trim();
        return value.Length <= 512;
    }

    private static bool IsCanonicalAndroidId(string? value) => value is { Length: 16 } && value.All(char.IsAsciiHexDigit);
    private static bool IsSha256(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);
}
