namespace Mantarraya.Auth.Api.Models.Turnno;

public sealed class EmployeeBiometricRecord
{
    public long EmployeeId { get; init; }
    public string? AzurePersonId { get; init; }
    public string? PersonGroupId { get; init; }
    public string? EnrollmentStatus { get; init; }
    public DateTime? EnrollmentDate { get; init; }

    public bool HasBiometricRelation => !string.IsNullOrWhiteSpace(EnrollmentStatus);
}
