using System.Data;
using Dapper;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public interface ITurnnoEmployeeAttendanceRepository
{
    Task<EmployeeAttendanceRecord> RegisterAsync(
        long employeeId,
        DateTime? attendanceAtUtc,
        string? deviceId,
        decimal? identificationConfidence,
        CancellationToken cancellationToken);

    Task<RecentEmployeeAttendanceRecord?> GetRecentAsync(
        long employeeId,
        DateTime? referenceAtUtc,
        CancellationToken cancellationToken);
}

public sealed class TurnnoEmployeeAttendanceRepository : ITurnnoEmployeeAttendanceRepository
{
    private const string SqlConnectionSecretName = "sql-default-connection";

    private readonly ISecretProvider _secretProvider;

    public TurnnoEmployeeAttendanceRepository(ISecretProvider secretProvider)
    {
        _secretProvider = secretProvider;
    }

    public async Task<EmployeeAttendanceRecord> RegisterAsync(
        long employeeId,
        DateTime? attendanceAtUtc,
        string? deviceId,
        decimal? identificationConfidence,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        var result = await FaceDetectionTiming.MeasureAsync(FaceTimingStage.SqlExecuteRegister,
            () => connection.QuerySingleOrDefaultAsync<EmployeeAttendanceRecord>(
            new CommandDefinition(
                "[TURNNO].[RegisterEmployeeAttendance]",
                new
                {
                    EmployeeId = employeeId,
                    AttendanceAtUtc = attendanceAtUtc,
                    DeviceId = deviceId,
                    IdentificationConfidence = identificationConfidence
                },
                commandType: CommandType.StoredProcedure,
                cancellationToken: cancellationToken)));

        return result ?? throw new InvalidOperationException("RegisterEmployeeAttendance no devolvió resultado.");
    }

    public async Task<RecentEmployeeAttendanceRecord?> GetRecentAsync(
        long employeeId,
        DateTime? referenceAtUtc,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        return await FaceDetectionTiming.MeasureAsync(FaceTimingStage.SqlExecuteCooldown,
            () => connection.QuerySingleOrDefaultAsync<RecentEmployeeAttendanceRecord>(
            new CommandDefinition(
                "[TURNNO].[GetRecentEmployeeAttendance]",
                new
                {
                    EmployeeId = employeeId,
                    ReferenceAtUtc = referenceAtUtc
                },
                commandType: CommandType.StoredProcedure,
                cancellationToken: cancellationToken)));
    }

    private async Task<SqlConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connectionString = await FaceDetectionTiming.MeasureAsync(FaceTimingStage.SqlConnectionConfiguration,
            () => _secretProvider.GetSecretAsync(SqlConnectionSecretName, cancellationToken));
        return await FaceDetectionTiming.MeasureAsync(FaceTimingStage.SqlOpen, async () =>
        {
            var connection = new SqlConnection(connectionString);
            try { await connection.OpenAsync(cancellationToken); return connection; }
            catch { await connection.DisposeAsync(); throw; }
        });
    }
}
