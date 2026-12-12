using System.Data;
using System.Globalization;
using Dapper;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public interface IKioskDeviceAdministrationRepository
{
    Task<KioskPendingPage> PendingAsync(KioskPendingQuery query,CancellationToken ct);
    Task<KioskDeviceAdministrativeResult> AuthorizeAsync(Guid request,Guid subject,KioskDeviceAuthorizationRequest body,CancellationToken ct);
}
public sealed class KioskDeviceAdministrationRepository(ISecretProvider secrets):IKioskDeviceAdministrationRepository
{
    public async Task<KioskPendingPage> PendingAsync(KioskPendingQuery query,CancellationToken ct)
    {
        await using var connection=new SqlConnection(await secrets.GetSecretAsync("sql-default-connection",ct));await connection.OpenAsync(ct);
        using var rows=await connection.QueryMultipleAsync(new CommandDefinition("[TURNNO].[KioskDevicePreRegistration_GetPending]",new{
            query.PageNumber,query.PageSize,query.RequestType,query.AndroidId,query.DeviceKeyId,query.ExistingKioskDeviceId,
            CreatedFromUtc=query.CreatedFromUtc?.UtcDateTime,CreatedToUtc=query.CreatedToUtc?.UtcDateTime,
            LastAttemptFromUtc=query.LastAttemptFromUtc?.UtcDateTime,LastAttemptToUtc=query.LastAttemptToUtc?.UtcDateTime
        },commandType:CommandType.StoredProcedure,commandTimeout:10,cancellationToken:ct));
        var items=(await rows.ReadAsync<KioskPendingData>()).Select(x=>(object)new{
            x.RequestId,x.AndroidId,x.DeviceKeyId,x.KeyFingerprintSha256,x.RequestType,x.RequestStatus,
            CreatedAtUtc=DateTime.SpecifyKind(x.CreatedAtUtc,DateTimeKind.Utc),LastAttemptAtUtc=DateTime.SpecifyKind(x.LastAttemptAtUtc,DateTimeKind.Utc),x.AttemptCount,
            ExistingKioskDeviceId=x.ExistingKioskDeviceId?.ToString(CultureInfo.InvariantCulture),x.CanAuthorize,x.Reason
        }).ToArray();
        return new(items,query.PageNumber,query.PageSize,await rows.ReadSingleAsync<int>());
    }
    public async Task<KioskDeviceAdministrativeResult> AuthorizeAsync(Guid request,Guid subject,KioskDeviceAuthorizationRequest body,CancellationToken ct)
    {
        await using var connection=new SqlConnection(await secrets.GetSecretAsync("sql-default-connection",ct));await connection.OpenAsync(ct);
        var result=await connection.QuerySingleAsync<KioskDeviceAdministrativeResult>(new CommandDefinition("[TURNNO].[KioskDevicePreRegistration_Authorize]",
            new{RequestId=request,AuthorizedBySubject=subject.ToString("D"),DisplayName=body.DisplayName?.Trim(),AttendanceType=body.DeviceAttendanceType,
                AllowDeviceKeyRelink=body.AllowDeviceKeyRelink},commandType:CommandType.StoredProcedure,commandTimeout:10,cancellationToken:ct));
        if(result.AuthorizedAtUtc.HasValue)result.AuthorizedAtUtc=DateTime.SpecifyKind(result.AuthorizedAtUtc.Value,DateTimeKind.Utc);
        return result;
    }
}
