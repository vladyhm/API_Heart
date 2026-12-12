using System.Data;
using Dapper;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public interface ITurnnoKioskDeviceRepository
{
    Task<KioskDeviceRecord?> GetActiveByKeyIdAsync(string deviceKeyId, CancellationToken cancellationToken);
}

public sealed class TurnnoKioskDeviceRepository : ITurnnoKioskDeviceRepository
{
    private const string SqlConnectionSecretName = "sql-default-connection";
    private readonly ISecretProvider _secretProvider;

    public TurnnoKioskDeviceRepository(ISecretProvider secretProvider) => _secretProvider = secretProvider;

    public async Task<KioskDeviceRecord?> GetActiveByKeyIdAsync(string deviceKeyId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(deviceKeyId)) return null;
        await using var connection = await OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<KioskDeviceRecord>(new CommandDefinition(
            "[TURNNO].[GetActiveKioskDeviceByKeyId]",
            new { DeviceKeyId = deviceKeyId.Trim() },
            commandType: CommandType.StoredProcedure,
            cancellationToken: cancellationToken));
    }

    private async Task<SqlConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connectionString = await _secretProvider.GetSecretAsync(SqlConnectionSecretName, cancellationToken);
        var connection = new SqlConnection(connectionString);
        try { await connection.OpenAsync(cancellationToken); return connection; }
        catch { await connection.DisposeAsync(); throw; }
    }
}
