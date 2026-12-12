namespace Mantarraya.Auth.Api.Models.Turnno;

public sealed class EmployeeBiometricStatusResponse
{
    public long EmployeeId { get; init; }
    public string Status { get; init; } = "NONE";
    public bool CanEnroll { get; init; }
    public string? Message { get; init; }
}
