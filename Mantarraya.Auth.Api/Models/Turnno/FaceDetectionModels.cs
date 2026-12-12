using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.Turnno;

public sealed record FaceDetectionImage(byte[] Content, string ContentType);

public sealed record FaceIdentificationResult(
    string Status,
    string? Reason,
    long? EmployeeId,
    double? Confidence,
    double ConfidenceThreshold)
{
    public static FaceIdentificationResult NotIdentified(string reason, double confidenceThreshold) =>
        new("NOT_IDENTIFIED", reason, null, null, confidenceThreshold);
}

public sealed class FaceDetectionResponse
{
    [JsonPropertyName("configurationStage")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ConfigurationStage { get; init; }

    [JsonPropertyName("keyVaultStatusCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? KeyVaultStatusCode { get; init; }

    [JsonPropertyName("status")]
    public string Status { get; init; } = string.Empty;

    [JsonPropertyName("reason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; init; }

    [JsonPropertyName("employeeId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? EmployeeId { get; init; }

    [JsonPropertyName("attendanceId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? AttendanceId { get; init; }

    [JsonPropertyName("attendanceType")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AttendanceType { get; init; }

    [JsonPropertyName("deviceId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DeviceId { get; init; }

    [JsonPropertyName("attendanceAtUtc")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? AttendanceAtUtc { get; init; }

    [JsonPropertyName("confidence")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Confidence { get; init; }

    [JsonPropertyName("confidenceThreshold")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ConfidenceThreshold { get; init; }

    [JsonPropertyName("cooldownUntilUtc")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? CooldownUntilUtc { get; init; }
}

/// <summary>Solicitud firmada que crea una sesión Azure sin imagen del kiosko.</summary>
public sealed record LivenessSessionRequest(string? AttemptId, string? DeviceId, int RemainingBudgetMs);

public sealed record LivenessSessionResponse(
    string AttemptId,
    string SessionId,
    string SessionAuthorizationToken,
    int RemainingBudgetMs,
    string Status);

public sealed record LivenessCompleteRequest(string? AttemptId, string? DeviceId, string? SessionId, string? Digest);
public sealed record LivenessCancelRequest(string? AttemptId, string? DeviceId);

public sealed record FaceAccessResponse(
    string AttemptId,
    string Status,
    string? Reason = null,
    long? AttendanceId = null,
    string? DeviceId = null,
    string? AttendanceType = null,
    double? IdentificationConfidence = null,
    double? ConfidenceThreshold = null,
    int? RetryAfterSeconds = null,
    int? RetryAfterMs = null);
