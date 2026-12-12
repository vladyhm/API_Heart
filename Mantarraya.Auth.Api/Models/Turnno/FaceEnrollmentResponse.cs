using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.Turnno;

public sealed class FaceEnrollmentResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; init; }

    [JsonPropertyName("employeeId")]
    public long? EmployeeId { get; init; }

    [JsonPropertyName("enrollmentStatus")]
    public string EnrollmentStatus { get; init; } = "PENDING";

    [JsonPropertyName("code")]
    public string Code { get; init; } = string.Empty;

    [JsonPropertyName("message")]
    public string Message { get; init; } = string.Empty;

    [JsonPropertyName("diagnostics")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FaceEnrollmentDiagnostics? Diagnostics { get; init; }
}

// Only controlled metadata belongs in the HTTP response. Never include exception
// messages, stack traces, secret values, Azure identifiers or biometric content.
public sealed record FaceEnrollmentDiagnostics
{
    [JsonPropertyName("traceId")]
    public string TraceId { get; init; } = string.Empty;

    [JsonPropertyName("stage")]
    public string Stage { get; init; } = string.Empty;

    [JsonPropertyName("errorType")]
    public string ErrorType { get; init; } = string.Empty;

    [JsonPropertyName("upstreamStatus")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? UpstreamStatus { get; init; }

    [JsonPropertyName("providerCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProviderCode { get; init; }

    [JsonPropertyName("sqlErrorNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? SqlErrorNumber { get; init; }
}
