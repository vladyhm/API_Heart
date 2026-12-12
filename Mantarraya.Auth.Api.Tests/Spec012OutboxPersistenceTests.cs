using System.Data;
using Microsoft.Data.SqlClient;
using static Spec012TestFixtures;

internal static partial class Spec012PreRegistrationPersistenceTests
{
    private static async Task<(string? Kind,Guid Event,Guid Lease)> Claim()
    {
        await using var c=Spec012SqlValidation.Connection(_configuration);await c.OpenAsync();
        await using var command=c.CreateCommand();command.CommandText=Q("KioskDeviceNotification_Claim");command.CommandType=CommandType.StoredProcedure;
        var lease=Guid.NewGuid();command.Parameters.AddWithValue("@WorkerLeaseId",lease);
        await using var r=await command.ExecuteReaderAsync();return await r.ReadAsync()?(r.GetString(0),r.GetGuid(1),lease):(null,Guid.Empty,lease);
    }
    private static async Task Recipients(Guid e,Guid lease,bool present=true)
    {
        await Sql($"""
            DECLARE @r [{_schema}].[KioskDeviceNotificationRecipients];
            IF @present=1 INSERT @r VALUES('00000000-0000-0000-0000-000000000012',12,CONVERT(binary(32),12));
            EXEC {Q("KioskDeviceNotification_RecordRecipients")} @EventId=@e,@LeaseId=@l,@Result=@result,@Recipients=@r;
            """,new SqlParameter("@e",e),new SqlParameter("@l",lease),new SqlParameter("@present",present),new SqlParameter("@result",present?"DISCOVERED":"NO_RECIPIENTS"));
    }
    private static async Task ClearOwnOutbox()=>await Sql($"DELETE FROM {Q("KioskDeviceNotificationDelivery")};DELETE FROM {Q("KioskDeviceNotificationOutbox")};");
    private static async Task OutboxPersistence()
    {
        await ClearOwnOutbox();using var a=new Identity();var r=await Register(Android(),a);
        // 50 candidatos sin reservarlos: una sola reserva por llamada aun con backlog.
        await Sql($"""
            DECLARE @n int=0;
            WHILE @n<49 BEGIN
             DECLARE @r uniqueidentifier=NEWID(),@a nvarchar(100)=LOWER(LEFT(REPLACE(CONVERT(nvarchar(36),NEWID()),'-',''),16)),@now datetime2(7)=SYSUTCDATETIME();
             INSERT {Q("KioskDevicePreRegistration")}(PreRegistrationId,AndroidId,DeviceKeyId,PublicKey,KeyFingerprint,RequestType,Status,CreatedAtUtc,LastAttemptAtUtc)
             VALUES(@r,@a,CONVERT(nvarchar(36),NEWID()),@p,@f,N'NEW',N'PENDING',@now,@now);
             INSERT {Q("KioskDeviceNotificationOutbox")}(PreRegistrationId,RequestType)VALUES(@r,N'NEW');SET @n+=1;
            END;
            """,new SqlParameter("@p",a.PublicKey),new SqlParameter("@f",a.Fingerprint));
        var first=await Claim();Check(first.Kind=="DISCOVERY","Discovery missing");
        Check(Convert.ToInt32(await Sql($"SELECT SUM(DiscoveryAttempts) FROM {Q("KioskDeviceNotificationOutbox")}"))==1,"Batch reserved 50");
        await ClearOwnOutbox();
        using var b=new Identity();await Register(Android(),b);var work=await Claim();
        await Recipients(work.Event,work.Lease);
        Check(Convert.ToInt32(await Sql($"SELECT COUNT(*) FROM {Q("KioskDeviceNotificationOutbox")} WHERE EventId=@e AND DiscoveryAttempts=1 AND Status=N'PROCESSING' AND DATEDIFF(second,SYSUTCDATETIME(),NextDiscoveryAtUtc) BETWEEN 28 AND 30",new SqlParameter("@e",work.Event)))==1,"Successful first discovery closed/retry schedule");
        var delivery=await Claim();Check(delivery.Kind=="DELIVERY","Delivery missing");
        await Sql($"DECLARE @d binary(32)=CONVERT(binary(32),12);EXEC {Q("KioskDeviceNotification_CompleteDelivery")} @EventId=@e,@TokenDigest=@d,@LeaseId=@l,@Result='SENT'",new SqlParameter("@e",work.Event),new SqlParameter("@l",delivery.Lease));
        for(var round=2;round<=4;round++)
        {
            await Sql($"UPDATE {Q("KioskDeviceNotificationOutbox")} SET NextDiscoveryAtUtc=DATEADD(second,-1,SYSUTCDATETIME()) WHERE EventId=@e",new SqlParameter("@e",work.Event));
            var next=await Claim();Check(next.Kind=="DISCOVERY"&&next.Event==work.Event,"Next successful discovery missing");
            await Recipients(work.Event,next.Lease);
        }
        Check((await Claim()).Kind is null,"Fifth discovery created");
        Check(Convert.ToInt32(await Sql($"SELECT COUNT(*) FROM {Q("KioskDeviceNotificationDelivery")} WHERE EventId=@e AND Status=N'SENT' AND Attempts=1",new SqlParameter("@e",work.Event)))==1,"SENT recreated");
        Check(Convert.ToInt32(await Sql($"SELECT COUNT(*) FROM {Q("KioskDeviceNotificationOutbox")} WHERE EventId=@e AND Status=N'COMPLETED' AND DiscoveryAttempts=4",new SqlParameter("@e",work.Event)))==1,"Event prematurely/finally terminalized");
        Pass("outbox-50-candidatos-claim-unitario-cuatro-rondas-y-SENT-dedupe");
        await ClearOwnOutbox();using var c=new Identity();await Register(Android(),c);
        for(var round=1;round<=4;round++)
        {
            var next=await Claim();Check(next.Kind=="DISCOVERY","Lost lease discovery");
            await Sql($"UPDATE {Q("KioskDeviceNotificationOutbox")} SET LeaseUntilUtc=DATEADD(second,-1000,SYSUTCDATETIME()) WHERE EventId=@e",new SqlParameter("@e",next.Event));
            await Recipients(next.Event,next.Lease); // tardío: debe ignorarse.
        }
        Check((await Claim()).Kind is null,"Lost fourth lease got fifth");
        Check(Convert.ToInt32(await Sql($"SELECT COUNT(*) FROM {Q("KioskDeviceNotificationOutbox")} WHERE DiscoveryAttempts=4 AND Status=N'FAILED' AND LastErrorCode='NO_RECIPIENTS'"))==1,"No recipients not closed");
        Pass("outbox-leases-perdidos-CAS-cuarta-sin-quinta-ni-tokens");
    }
    private static async Task OutboxDeliveryBudget()
    {
        await ClearOwnOutbox();using var a=new Identity();await Register(Android(),a);var discovery=await Claim();await Recipients(discovery.Event,discovery.Lease);
        await Sql($"UPDATE {Q("KioskDeviceNotificationOutbox")} SET NextDiscoveryAtUtc=DATEADD(day,1,SYSUTCDATETIME())");
        for(var attempt=1;attempt<=4;attempt++)
        {
            var delivery=await Claim();Check(delivery.Kind=="DELIVERY","Delivery retry missing");
            await Sql($"DECLARE @d binary(32)=CONVERT(binary(32),12);EXEC {Q("KioskDeviceNotification_CompleteDelivery")} @EventId=@e,@TokenDigest=@d,@LeaseId=@l,@Result='RETRY',@ErrorCode='TRANSPORT_UNAVAILABLE'",new SqlParameter("@e",delivery.Event),new SqlParameter("@l",delivery.Lease));
            if(attempt<4)
                await Sql($"UPDATE {Q("KioskDeviceNotificationDelivery")} SET NextAttemptAtUtc=DATEADD(second,-1,SYSUTCDATETIME()) WHERE EventId=@e",new SqlParameter("@e",delivery.Event));
        }
        Check((await Claim()).Kind is null,"Fifth delivery claimed");
        Check(Convert.ToInt32(await Sql($"SELECT COUNT(*) FROM {Q("KioskDeviceNotificationDelivery")} WHERE Status=N'FAILED' AND Attempts=4 AND LeaseId IS NULL"))==1,"Delivery budget not terminal");
        Check(Convert.ToInt32(await Sql($"SELECT COUNT(*) FROM {Q("KioskDevicePreRegistration")} WHERE Status=N'PENDING'"))>0,"Push failure removed request");
        Pass("outbox-cuatro-entregas-fallidas-sin-quinta-solicitud-conservada");
    }
}
