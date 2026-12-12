using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.Turnno;

public sealed class EmployeeBiometricStatusRequest
{
    [Required]
    [JsonPropertyName("employeeId")]
    [JsonNumberHandling(JsonNumberHandling.Strict)]
    public long? EmployeeId { get; init; }
}
