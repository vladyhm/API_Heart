using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.Turnno
{
    public sealed class RegisterEmployeeResponse
    {
        [JsonPropertyName("success")]
        public bool Success => EmployeeId.HasValue && (ResultCode == 0 || ResultCode == 1);

        [JsonPropertyName("employeeId")]
        public long? EmployeeId { get; init; }

        [JsonPropertyName("resultCode")]
        public int ResultCode { get; init; }

        [JsonPropertyName("resultMessage")]
        public string ResultMessage { get; init; } = string.Empty;
    }
}
