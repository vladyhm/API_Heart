using System.Data;
using Dapper;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public interface ITurnnoEmployeeBiometricsRepository
{
    Task<EmployeeBiometricRecord?> GetAsync(long employeeId, CancellationToken cancellationToken);
    Task<EmployeeBiometricRecord?> GetStatusAsync(long employeeId, CancellationToken cancellationToken);
    Task<EmployeeBiometricRecord> UpsertAsync(long employeeId, string? azurePersonId, string? personGroupId,
        string enrollmentStatus, DateTime? enrollmentDate, CancellationToken cancellationToken);
    Task<EmployeeBiometricRecord> UpdateStatusAsync(long employeeId, string enrollmentStatus,
        DateTime? enrollmentDate, CancellationToken cancellationToken);
}

public sealed class TurnnoEmployeeBiometricsRepository : ITurnnoEmployeeBiometricsRepository
{
    private const string SqlConnectionSecretName = "sql-default-connection";
    private readonly ISecretProvider _secretProvider;

    public TurnnoEmployeeBiometricsRepository(ISecretProvider secretProvider)
    {
        _secretProvider = secretProvider;
    }

    public async Task<EmployeeBiometricRecord?> GetAsync(long employeeId, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        var result = await connection.QuerySingleOrDefaultAsync<EmployeeBiometricRecord>(
            new CommandDefinition(
                "[TURNNO].[GetEmployeeBiometric]",
                new { EmployeeId = employeeId },
                commandType: CommandType.StoredProcedure,
                cancellationToken: cancellationToken));

        return result;
    }

    public Task<EmployeeBiometricRecord?> GetStatusAsync(long employeeId, CancellationToken cancellationToken) =>
        GetAsync(employeeId, cancellationToken);

    public async Task<EmployeeBiometricRecord> UpsertAsync(
        long employeeId,
        string? azurePersonId,
        string? personGroupId,
        string enrollmentStatus,
        DateTime? enrollmentDate,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        var result = await connection.QuerySingleOrDefaultAsync<EmployeeBiometricRecord>(
            new CommandDefinition(
                "[TURNNO].[UpsertEmployeeBiometric]",
                new
                {
                    EmployeeId = employeeId,
                    AzurePersonId = azurePersonId,
                    PersonGroupId = personGroupId,
                    EnrollmentStatus = enrollmentStatus,
                    EnrollmentDate = enrollmentDate
                },
                commandType: CommandType.StoredProcedure,
                cancellationToken: cancellationToken));

        return result ?? throw new InvalidOperationException("EmployeeBiometrics no devolvió resultado.");
    }

    public async Task<EmployeeBiometricRecord> UpdateStatusAsync(
        long employeeId,
        string enrollmentStatus,
        DateTime? enrollmentDate,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        var result = await connection.QuerySingleOrDefaultAsync<EmployeeBiometricRecord>(
            new CommandDefinition(
                "[TURNNO].[UpdateEnrollmentStatus]",
                new
                {
                    EmployeeId = employeeId,
                    EnrollmentStatus = enrollmentStatus,
                    EnrollmentDate = enrollmentDate
                },
                commandType: CommandType.StoredProcedure,
                cancellationToken: cancellationToken));

        return result ?? throw new InvalidOperationException("No se pudo actualizar EmployeeBiometrics.");
    }

    private async Task<SqlConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connectionString = await _secretProvider.GetSecretAsync(SqlConnectionSecretName, cancellationToken);
        var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }
}
