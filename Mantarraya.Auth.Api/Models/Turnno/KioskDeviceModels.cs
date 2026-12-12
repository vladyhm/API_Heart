namespace Mantarraya.Auth.Api.Models.Turnno;

public sealed record KioskDeviceRecord(
    long KioskDeviceId,
    string AndroidId,
    string DeviceKeyId,
    byte[] PublicKey,
    string KeyFingerprint,
    string DisplayName,
    string DeviceAttendanceType,
    string Status,
    DateTime RegisteredAtUtc,
    DateTime? LastSeenAtUtc,
    DateTime? RevokedAtUtc);
