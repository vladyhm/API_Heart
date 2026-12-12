using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Mantarraya.Auth.Api.Models.Turnno;

namespace Mantarraya.Auth.Api.Services;

public sealed class KioskDeviceProofValidator(TimeProvider clock)
{
    public const string Root = "/api/turnno/kiosk-devices";
    private static readonly string[] Fields = ["androidId", "deviceKeyId", "publicKeyBase64", "keyFingerprintSha256"];

    public KioskDeviceProofValidation Validate(HttpRequest request, byte[] body)
    {
        var invalid = new KioskDeviceProofValidation(false, "DEVICE_SIGNATURE_INVALID");
        if (body.Length is 0 or > 4096 || request.Method != "POST" || request.QueryString.HasValue ||
            (request.Path.Value != Root + "/validation" && request.Path.Value != Root + "/preregistrations")) return invalid;
        try
        {
            using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 8 });
            if (document.RootElement.ValueKind != JsonValueKind.Object) return invalid;
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
                if (!Fields.Contains(property.Name, StringComparer.Ordinal) || property.Value.ValueKind != JsonValueKind.String ||
                    !values.TryAdd(property.Name, property.Value.GetString()!)) return invalid;
            if (values.Count != Fields.Length) return invalid;
            var androidId = values["androidId"].ToLowerInvariant();
            var keyId = values["deviceKeyId"].Trim();
            var fingerprint = values["keyFingerprintSha256"].ToLowerInvariant();
            if (androidId.Length != 16 || !androidId.All(char.IsAsciiHexDigit) ||
                keyId.Length is < 1 or > 128 || keyId.Any(c => c < 33 || c > 126) ||
                fingerprint.Length != 64 || !fingerprint.All(char.IsAsciiHexDigit) || values["publicKeyBase64"].Length > 684) return invalid;
            var publicKey = Convert.FromBase64String(values["publicKeyBase64"]);
            if (publicKey.Length is 0 or > 512 || Convert.ToHexString(SHA256.HashData(publicKey)).ToLowerInvariant() != fingerprint) return invalid;
            if (!Header(request, TurnnoDeviceRequestSignatureValidator.DeviceKeyIdHeader, out var headerKey) || headerKey != keyId ||
                !Header(request, TurnnoDeviceRequestSignatureValidator.NonceHeader, out var nonce) ||
                !Guid.TryParseExact(nonce, "D", out var nonceId) || nonceId.ToString("D") != nonce ||
                !Header(request, TurnnoDeviceRequestSignatureValidator.TimeHeader, out var time) ||
                !DateTimeOffset.TryParseExact(time, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp) ||
                timestamp.Offset != TimeSpan.Zero || timestamp.ToString("O", CultureInfo.InvariantCulture) != time ||
                !Header(request, TurnnoDeviceRequestSignatureValidator.SignatureHeader, out var signatureValue)) return invalid;
            var signature = Convert.FromBase64String(signatureValue);
            var canonical = TurnnoDeviceRequestSignatureValidator.CanonicalPayload(request.Method, request.Path.Value!,
                Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant(), nonce, timestamp);
            if (!TurnnoDeviceRequestSignatureValidator.VerifyCanonicalSignature(publicKey, signature, canonical, strictP256: true)) return invalid;
            if ((clock.GetUtcNow() - timestamp).Duration() > TimeSpan.FromMinutes(5))
                return new(false, "DEVICE_PROOF_EXPIRED");
            return new(true, "VALID", new(androidId, keyId, publicKey, fingerprint), timestamp,
                SHA256.HashData(Encoding.UTF8.GetBytes(nonce)));
        }
        catch (Exception ex) when (ex is JsonException or FormatException or CryptographicException or ArgumentException)
        { return invalid; }
    }

    private static bool Header(HttpRequest request, string name, out string value)
    {
        value = "";
        if (!request.Headers.TryGetValue(name, out var entries) || entries.Count != 1) return false;
        value = entries[0] ?? "";
        return value.Length is > 0 and <= 512 && !string.IsNullOrWhiteSpace(value);
    }
}
