using System.Data;
using Dapper;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public interface IKioskDeviceProtectionRepository
{
    Task<KioskDeviceProtectionResult> ProtectAsync(string fingerprint, byte[] nonceHash,
        DateTimeOffset signedAt, string operation, CancellationToken cancellationToken);
}

public sealed class KioskDeviceProtectionRepository(ISecretProvider secrets) : IKioskDeviceProtectionRepository
{
    public async Task<KioskDeviceProtectionResult> ProtectAsync(string fingerprint, byte[] nonceHash,
        DateTimeOffset signedAt, string operation, CancellationToken cancellationToken)
    {
        var connectionString = await secrets.GetSecretAsync("sql-default-connection", cancellationToken);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        var parameters = new DynamicParameters();
        parameters.Add("Fingerprint", fingerprint, DbType.AnsiStringFixedLength, size: 64);
        parameters.Add("NonceHash", nonceHash, DbType.Binary, size: 32);
        parameters.Add("SignedAtUtc", signedAt, DbType.DateTimeOffset);
        parameters.Add("Operation", operation, DbType.String, size: 16);
        return await connection.QuerySingleAsync<KioskDeviceProtectionResult>(new CommandDefinition(
            "[TURNNO].[KioskDeviceRequest_Protect]", parameters, commandType: CommandType.StoredProcedure,
            commandTimeout: 5, cancellationToken: cancellationToken));
    }
}
