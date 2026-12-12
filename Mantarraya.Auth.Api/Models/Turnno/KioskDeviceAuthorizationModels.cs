namespace Mantarraya.Auth.Api.Models.Turnno;

public sealed record KioskDeviceApiError(string Category, string Reason, int? RetryAfterSeconds = null);
public sealed record KioskDeviceValidationResponse(string Outcome, string? KioskDeviceId);
public sealed record KioskDeviceProtectionResult(string Outcome, int? RetryAfterSeconds);
public sealed record KioskDevicePublicIdentity(string AndroidId, string DeviceKeyId, byte[] PublicKey, string KeyFingerprint);
public sealed record KioskDeviceProofValidation(bool Success, string Reason, KioskDevicePublicIdentity? Identity = null,
    DateTimeOffset SignedAtUtc = default, byte[]? NonceHash = null);

// Proyección interna: nunca serializar esta fila con material público/histórico al cliente.
public sealed class KioskDeviceAuthorizationState
{
    public long? KioskDeviceId { get; set; }
    public string? AndroidId { get; set; }
    public string? DeviceKeyId { get; set; }
    public byte[]? PublicKey { get; set; }
    public string? KeyFingerprint { get; set; }
    public string? Status { get; set; }
    public string? CandidateStatus { get; set; }
}
