using System.Data;
using Dapper;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;
public interface IKioskDeviceNotificationRepository
{
    Task<KioskNotificationWork?> ClaimAsync(Guid lease,CancellationToken ct);
    Task RecordRecipientsAsync(KioskNotificationWork work,IReadOnlyList<KioskNotificationRecipient> recipients,string result,string? error,CancellationToken ct);
    Task CompleteAsync(KioskNotificationWork work,string result,string? error,CancellationToken ct);
}
public sealed class KioskDeviceNotificationRepository(ISecretProvider secrets):IKioskDeviceNotificationRepository
{
    private async Task<SqlConnection> Open(CancellationToken ct){var c=new SqlConnection(await secrets.GetSecretAsync("sql-default-connection",ct));try{await c.OpenAsync(ct);return c;}catch{await c.DisposeAsync();throw;}}
    public async Task<KioskNotificationWork?> ClaimAsync(Guid lease,CancellationToken ct)
    {
        await using var c=await Open(ct);
        return await c.QuerySingleOrDefaultAsync<KioskNotificationWork>(new CommandDefinition("[TURNNO].[KioskDeviceNotification_Claim]",new{WorkerLeaseId=lease,BatchSize=1,LeaseSeconds=60},commandType:CommandType.StoredProcedure,commandTimeout:5,cancellationToken:ct));
    }
    public async Task RecordRecipientsAsync(KioskNotificationWork w,IReadOnlyList<KioskNotificationRecipient> recipients,string result,string? error,CancellationToken ct)
    {
        var table=new DataTable();table.Columns.Add("UserId",typeof(Guid));table.Columns.Add("DeviceRegistrationId",typeof(int));table.Columns.Add("TokenDigest",typeof(byte[]));
        foreach(var r in recipients.GroupBy(x=>Convert.ToHexString(x.Digest)).Select(x=>x.First()))table.Rows.Add(r.UserId,r.DeviceRegistrationId,r.Digest);
        await using var c=await Open(ct);
        await c.ExecuteAsync(new CommandDefinition("[TURNNO].[KioskDeviceNotification_RecordRecipients]",new{w.EventId,w.LeaseId,Result=result,ErrorCode=error,Recipients=table.AsTableValuedParameter("TURNNO.KioskDeviceNotificationRecipients")},commandType:CommandType.StoredProcedure,commandTimeout:5,cancellationToken:ct));
    }
    public async Task CompleteAsync(KioskNotificationWork w,string result,string? error,CancellationToken ct)
    {
        await using var c=await Open(ct);
        await c.ExecuteAsync(new CommandDefinition("[TURNNO].[KioskDeviceNotification_CompleteDelivery]",new{w.EventId,w.TokenDigest,w.LeaseId,Result=result,ErrorCode=error},commandType:CommandType.StoredProcedure,commandTimeout:5,cancellationToken:ct));
    }
}
