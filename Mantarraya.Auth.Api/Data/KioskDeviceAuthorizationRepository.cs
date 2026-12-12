using System.Data;
using Dapper;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public interface IKioskDeviceAuthorizationRepository
{
    Task<KioskDeviceAuthorizationState?> GetStateAsync(string androidId, string keyId, string fingerprint, CancellationToken ct);
}

public sealed class KioskDeviceAuthorizationRepository(ISecretProvider secrets) : IKioskDeviceAuthorizationRepository
{
    public async Task<KioskDeviceAuthorizationState?> GetStateAsync(string androidId, string keyId, string fingerprint, CancellationToken ct)
    {
        var connectionString = await secrets.GetSecretAsync("sql-default-connection", ct);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(ct);
        var parameters = new DynamicParameters();
        parameters.Add("AndroidId", androidId, DbType.String, size: 100);
        parameters.Add("DeviceKeyId", keyId, DbType.String, size: 128);
        parameters.Add("Fingerprint", fingerprint, DbType.AnsiStringFixedLength, size: 64);
        return await connection.QuerySingleOrDefaultAsync<KioskDeviceAuthorizationState>(new CommandDefinition(
            "[TURNNO].[KioskDevice_GetAuthorizationState]", parameters, commandType: CommandType.StoredProcedure,
            commandTimeout: 5, cancellationToken: ct));
    }
}
