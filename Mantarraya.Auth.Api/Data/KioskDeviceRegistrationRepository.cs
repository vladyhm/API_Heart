using System.Data;
using Dapper;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public interface IKioskDeviceRegistrationRepository
{
    Task<KioskDevicePreRegistrationResult> PreRegisterAsync(KioskDevicePublicIdentity identity, CancellationToken ct);
}

public sealed class KioskDeviceRegistrationRepository(ISecretProvider secrets) : IKioskDeviceRegistrationRepository
{
    public async Task<KioskDevicePreRegistrationResult> PreRegisterAsync(KioskDevicePublicIdentity identity, CancellationToken ct)
    {
        var connectionString = await secrets.GetSecretAsync("sql-default-connection", ct);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(ct);
        var parameters = new DynamicParameters();
        parameters.Add("AndroidId",identity.AndroidId,DbType.String,size:100);
        parameters.Add("DeviceKeyId",identity.DeviceKeyId,DbType.String,size:128);
        parameters.Add("PublicKey",identity.PublicKey,DbType.Binary,size:512);
        parameters.Add("Fingerprint",identity.KeyFingerprint,DbType.AnsiStringFixedLength,size:64);
        return await connection.QuerySingleAsync<KioskDevicePreRegistrationResult>(new CommandDefinition(
            "[TURNNO].[KioskDevice_PreRegister]",parameters,commandType:CommandType.StoredProcedure,commandTimeout:10,cancellationToken:ct));
    }
}
