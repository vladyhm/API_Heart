namespace Mantarraya.Auth.Api.Models.Turnno;

public class EmployeeAttendanceRecord
{
    public long AttendanceId { get; init; }
    public long EmployeeId { get; init; }
    public string? AttendanceType { get; init; }
    public DateTime AttendanceAtUtc { get; init; }
    public DateTime CreatedAt { get; init; }
    public string? DeviceId { get; init; }
    public decimal? IdentificationConfidence { get; init; }
}

public sealed class RecentEmployeeAttendanceRecord : EmployeeAttendanceRecord
{
    public bool IsWithinCooldown { get; init; }
}
