using System.Data;
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using static Spec012TestFixtures;

// Solo se ejecuta con flag remoto explícito. Todos los cambios de datos se limitan a esquema nuevo propio.
internal static partial class Spec012PreRegistrationPersistenceTests
{
    private static string _schema="",_configuration="";
    private static string Q(string name)=>$"[{_schema}].[{name}]";
    private static readonly List<string> Passed=[];
    internal static async Task<int> RunAsync(string configuration)
    {
        _configuration=configuration;_schema="SPEC012_FIXTURE_"+Guid.NewGuid().ToString("N")[..12];
        var created=false;
        try
        {
            await Sql($"CREATE SCHEMA [{_schema}]");created=true;
            var baseline=File.ReadAllText("API/DataBase/TURNNO/011_CreateTable_KioskDevice.sql");
            await Batches(baseline);
            foreach(var file in Spec012SqlValidation.Scripts)await Batches(File.ReadAllText("API/DataBase/TURNNO/"+file));
            await Batches(File.ReadAllText("API/DataBase/TURNNO/015_SPEC012_Administration.sql"));
            await Batches(File.ReadAllText("API/DataBase/TURNNO/015_SPEC012_Notifications.sql"));
            await IdempotenceAndLatest();await Concurrent();await HistoryAndRestricted();await Atomicity();await ReplayQuotaAndPurge();
            await AdministrativeApproval();await AdministrativeConflicts();await AdministrativeAtomicity();
            await OutboxPersistence();await OutboxDeliveryBudget();
            await CatalogEligibility();
            Console.WriteLine($"SPEC012_SQL_FIXTURE_PASSED cases={Passed.Count} existing-business-tables-untouched");return 0;
        }
        catch(SqlException ex){Console.WriteLine($"SPEC012_SQL_FIXTURE_FAILED SQL_NUMBER={ex.Number} LINE={ex.LineNumber}");if(ex.Number==102)Console.WriteLine("FIXTURE_SYNTAX_DIAGNOSTIC="+ex.Message);return 2;}
        catch(InvalidOperationException ex){Console.WriteLine($"SPEC012_SQL_FIXTURE_ASSERTION={ex.Message}");return 2;}
        catch(Exception ex){Console.WriteLine($"SPEC012_SQL_FIXTURE_FAILED TYPE={ex.GetType().Name}");return 2;}
        finally
        {
            if(created)
            {
                try
                {
                    foreach(var procedure in new[]{"KioskAdministration_CheckAccess","KioskAdministration_GetNotificationRecipients","KioskDeviceNotification_Claim","KioskDeviceNotification_RecordRecipients","KioskDeviceNotification_CompleteDelivery","KioskDevicePreRegistration_GetPending","KioskDevicePreRegistration_Authorize","KioskDevice_PreRegister","KioskDeviceRequest_Protect","KioskDevice_GetAuthorizationState"})
                        await Sql($"DROP PROCEDURE IF EXISTS {Q(procedure)}");
                    foreach(var table in new[]{"DeviceRegistrations","UserRoles","Roles","ApplicationUsers","Applications","Users","KioskDeviceNotificationDelivery","KioskDeviceNotificationOutbox","KioskDevicePreRegistration","KioskDeviceRequestNonce","KioskDeviceRequestRateWindow","KioskDevice"})
                        await Sql($"DROP TABLE IF EXISTS {Q(table)}");
                    await Sql($"IF TYPE_ID(N'{_schema}.KioskDeviceNotificationRecipients') IS NOT NULL DROP TYPE {Q("KioskDeviceNotificationRecipients")}");
                    await Sql($"DROP SCHEMA [{_schema}]");Console.WriteLine("SPEC012_SQL_OWN_FIXTURE_CLEANED");
                }
                catch(Exception ex){Console.WriteLine($"SPEC012_SQL_OWN_FIXTURE_CLEANUP_PENDING TYPE={ex.GetType().Name} SCHEMA={_schema}");}
            }
        }
    }
    private static async Task Batches(string script)
    {
        script=script.Replace("[TURNNO]",$"[{_schema}]").Replace("TURNNO.",_schema+".").Replace("TURNNO:",_schema+":").Replace("security.",_schema+".");
        foreach(var batch in System.Text.RegularExpressions.Regex.Split(script,@"(?im)^GO\s*(?:--[^\r\n]*)?$"))
            if(!string.IsNullOrWhiteSpace(batch))await Sql(batch);
    }
    private static async Task<object?> Sql(string text,params SqlParameter[] parameters)
    {
        await using var connection=Spec012SqlValidation.Connection(_configuration);await connection.OpenAsync();
        await using var command=connection.CreateCommand();command.CommandTimeout=30;command.CommandText=text;command.Parameters.AddRange(parameters);
        return await command.ExecuteScalarAsync();
    }
    private static async Task<(string Outcome,Guid? Id)> Register(string android,Identity identity)
    {
        await using var connection=Spec012SqlValidation.Connection(_configuration);await connection.OpenAsync();
        await using var command=connection.CreateCommand();command.CommandType=CommandType.StoredProcedure;command.CommandText=Q("KioskDevice_PreRegister");command.CommandTimeout=20;
        command.Parameters.AddWithValue("@AndroidId",android);command.Parameters.AddWithValue("@DeviceKeyId",identity.KeyId);
        command.Parameters.Add("@PublicKey",SqlDbType.VarBinary,512).Value=identity.PublicKey;
        command.Parameters.Add("@Fingerprint",SqlDbType.Char,64).Value=identity.Fingerprint;
        await using var reader=await command.ExecuteReaderAsync();await reader.ReadAsync();
        return(reader.GetString(0),reader.FieldCount>1&&!reader.IsDBNull(1)?reader.GetGuid(1):null);
    }
    private static async Task<string> Protect(Identity id,byte[] nonce)
    {
        var time=(DateTime)(await Sql("SELECT SYSUTCDATETIME()"))!;
        await using var connection=Spec012SqlValidation.Connection(_configuration);await connection.OpenAsync();
        await using var command=connection.CreateCommand();command.CommandType=CommandType.StoredProcedure;command.CommandText=Q("KioskDeviceRequest_Protect");
        command.Parameters.Add("@Fingerprint",SqlDbType.Char,64).Value=id.Fingerprint;
        command.Parameters.Add("@NonceHash",SqlDbType.Binary,32).Value=nonce;
        command.Parameters.AddWithValue("@SignedAtUtc",new DateTimeOffset(DateTime.SpecifyKind(time,DateTimeKind.Utc)));
        command.Parameters.AddWithValue("@Operation","PREREGISTER");
        return (string)(await command.ExecuteScalarAsync())!;
    }
    private static string Android()=>Guid.NewGuid().ToString("N")[..16];
    private static async Task<string> Approve(Guid request,string? name=null,string? type=null,bool relink=false)
    {
        return (string)(await Sql($"EXEC {Q("KioskDevicePreRegistration_Authorize")} @RequestId=@r,@AuthorizedBySubject=N'00000000-0000-0000-0000-000000000012',@DisplayName=@n,@AttendanceType=@t,@AllowDeviceKeyRelink=@l",
            new SqlParameter("@r",request),new SqlParameter("@n",(object?)name??DBNull.Value),new SqlParameter("@t",(object?)type??DBNull.Value),new SqlParameter("@l",relink)))!;
    }
    private static async Task AdministrativeApproval()
    {
        var android=Android();using var a=new Identity();using var b=new Identity();var first=await Register(android,a);
        Check(await Approve(first.Id!.Value)=="INVALID_AUTHORIZATION_PAYLOAD","Missing NEW metadata");
        var results=await Task.WhenAll(Enumerable.Range(0,2).Select(_=>Approve(first.Id.Value,"Synthetic NEW","EXIT")));
        Check(results.Count(x=>x=="AUTHORIZED")==1&&results.Count(x=>x=="ALREADY_AUTHORIZED")==1,"Concurrent authorization");
        Check(await Approve(first.Id.Value,"Different","EXIT")=="AUTHORIZATION_PAYLOAD_CONFLICT","Repeat payload");
        var existing=Convert.ToInt64(await Sql($"SELECT KioskDeviceId FROM {Q("KioskDevice")} WHERE AndroidId=@a",new SqlParameter("@a",android)));
        var updated=await Register(android,b);
        await Sql($"UPDATE {Q("KioskDevice")} SET LastSeenAtUtc=SYSUTCDATETIME() WHERE KioskDeviceId=@d",new SqlParameter("@d",existing));
        Check(await Approve(updated.Id!.Value)=="RELINK_CONFIRMATION_REQUIRED","Implicit relink");
        Check(await Approve(updated.Id.Value,relink:true)=="AUTHORIZED","UPDATE approval");
        Check(Convert.ToInt32(await Sql($"SELECT COUNT(*) FROM {Q("KioskDevice")} WHERE KioskDeviceId=@d AND AndroidId=@a AND DeviceKeyId=@k AND DisplayName=N'Synthetic NEW' AND DeviceAttendanceType=N'EXIT' AND RegisteredBySubject=N'00000000-0000-0000-0000-000000000012'",new SqlParameter("@d",existing),new SqlParameter("@a",android),new SqlParameter("@k",b.KeyId)))==1,"Metadata preservation");
        Check(await Approve(updated.Id.Value,relink:true)=="ALREADY_AUTHORIZED","UPDATE repeat");
        Pass("autorizacion-concurrente-NEW-UPDATE-metadatos-y-LastSeen");
    }
    private static async Task AdministrativeConflicts()
    {
        using var a=new Identity();using var b=new Identity();using var c=new Identity();var android=Android();
        var old=await Register(android,a);await Register(android,b);
        Check(await Approve(old.Id!.Value,"Synthetic","ENTRY")=="REQUEST_SUPERSEDED","Superseded approval");
        foreach(var status in new[]{"DISABLED","REVOKED"})
        {
            using var originalRestricted=new Identity();using var pendingRestricted=new Identity();
            var x=Android();await SeedDevice(x,originalRestricted,status);var r=await Register(x,pendingRestricted);
            Check(await Approve(r.Id!.Value,relink:true)=="DEVICE_"+status,"Restricted approval");
        }
        var changed=Android();var d=await SeedDevice(changed,c,"ACTIVE");using var next=new Identity();var pending=await Register(changed,next);
        await Sql($"UPDATE {Q("KioskDevice")} SET DisplayName=N'Changed synthetic' WHERE KioskDeviceId=@d",new SqlParameter("@d",d));
        Check(await Approve(pending.Id!.Value,relink:true)=="DEVICE_CHANGED","Snapshot conflict");
        Pass("solicitudes-sustituidas-restringidas-y-snapshot");
    }
    private static async Task AdministrativeAtomicity()
    {
        using var a=new Identity();var android=Android();var r=await Register(android,a);
        await Sql($"CREATE TRIGGER [{_schema}].[SPEC012_RejectAuthorization] ON {Q("KioskDevicePreRegistration")} AFTER UPDATE AS IF EXISTS(SELECT 1 FROM inserted WHERE Status=N'AUTHORIZED') THROW 50191,'SYNTHETIC_FAILURE',1;");
        var failed=false;try{await Approve(r.Id!.Value,"Synthetic","ENTRY");}catch(SqlException ex)when(ex.Number==50191){failed=true;}
        await Sql($"DROP TRIGGER [{_schema}].[SPEC012_RejectAuthorization]");
        Check(failed&&Convert.ToInt32(await Sql($"SELECT COUNT(*) FROM {Q("KioskDevice")} WHERE AndroidId=@a",new SqlParameter("@a",android)))==0,"Partial device insertion");
        Check(await Approve(r.Id!.Value,"Synthetic","ENTRY")=="AUTHORIZED","Rollback left unusable request");
        Pass("rollback-atomico-dispositivo-solicitud-auditoria");
    }
    private static void Pass(string name){Passed.Add(name);Console.WriteLine("PASS Spec012 SQL "+name);}
    private static async Task IdempotenceAndLatest()
    {
        var android=Android();using var a=new Identity();using var b=new Identity();
        var first=await Register(android,a);var lost=await Register(android,a);
        Check(first.Outcome=="PENDING_CREATED"&&lost.Outcome=="ALREADY_PENDING"&&first.Id==lost.Id,"Dedupe");
        var second=await Register(android,b);var old=await Register(android,a);
        Check(second.Outcome=="PENDING_CREATED"&&old.Outcome=="REQUEST_SUPERSEDED"&&old.Id==first.Id,"Latest");
        Check(Convert.ToInt32(await Sql($"SELECT COUNT(*) FROM {Q("KioskDevice")} WHERE AndroidId=@a",new SqlParameter("@a",android)))==0,"Unauthorized insertion");
        Check(Convert.ToInt32(await Sql($"SELECT COUNT(*) FROM {Q("KioskDeviceNotificationOutbox")}"))==2,"Duplicate event");
        Pass("respuesta-perdida-dedupe-actualidad-sin-autorizacion");
    }
    private static async Task Concurrent()
    {
        using var id=new Identity();var android=Android();
        var results=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>Register(android,id)));
        Check(results.Count(r=>r.Outcome=="PENDING_CREATED")==1&&results.All(r=>r.Id==results[0].Id),"Concurrent dedupe");
        Pass("concurrencia-cuatro-clientes-una-candidata");
    }
    private static async Task HistoryAndRestricted()
    {
        using var a=new Identity();using var b=new Identity();using var c=new Identity();var android=Android();
        var device=await SeedDevice(android,b,"ACTIVE");await SeedHistory(android,a,device);
        var candidate=await Register(android,c);var history=await Register(android,a);
        Check(candidate.Outcome=="PENDING_CREATED"&&history.Outcome=="REQUEST_NOT_CURRENT","Historical revival");
        var active=await Register(android,b);Check(active.Outcome=="ALREADY_AUTHORIZED","Current authorization");
        using var restrictedIdentity=new Identity();using var restrictedOther=new Identity();using var laterIdentity=new Identity();
        var restrictedAndroid=Android();var restricted=await SeedDevice(restrictedAndroid,restrictedIdentity,"DISABLED");await SeedHistory(restrictedAndroid,restrictedIdentity,restricted);
        var first=await Register(restrictedAndroid,restrictedIdentity);var repeat=await Register(restrictedAndroid,restrictedIdentity);
        Check(first.Outcome=="PENDING_CREATED"&&repeat.Id==first.Id&&repeat.Outcome=="ALREADY_PENDING","Restricted epoch");
        var withLater=Android();var device2=await SeedDevice(withLater,restrictedOther,"DISABLED");await SeedHistory(withLater,restrictedOther,device2);
        await Register(withLater,laterIdentity);Check((await Register(withLater,restrictedOther)).Outcome=="REQUEST_NOT_CURRENT","Restricted latest");
        Pass("A1-historia-y-restringidos-sin-reactivacion");
    }
    private static async Task<long> SeedDevice(string android,Identity id,string status)
    {
        return Convert.ToInt64(await Sql($"""
            INSERT {Q("KioskDevice")}(AndroidId,DeviceKeyId,PublicKey,KeyFingerprint,DisplayName,DeviceAttendanceType,Status,RevokedAtUtc)
            VALUES(@a,@k,@p,@f,N'SPEC012 synthetic',N'ENTRY',@s,CASE WHEN @s=N'REVOKED' THEN SYSUTCDATETIME() ELSE NULL END);SELECT CONVERT(bigint,SCOPE_IDENTITY());
            """,new SqlParameter("@a",android),new SqlParameter("@k",id.KeyId),new SqlParameter("@p",id.PublicKey),new SqlParameter("@f",id.Fingerprint),new SqlParameter("@s",status)));
    }
    private static async Task SeedHistory(string android,Identity id,long device)
    {
        await Sql($"""
            INSERT {Q("KioskDevicePreRegistration")}(AndroidId,DeviceKeyId,PublicKey,KeyFingerprint,RequestType,Status,
            AuthorizedBySubject,AuthorizedAtUtc,AuthorizedKioskDeviceId,AuthorizedDisplayName,AuthorizedAttendanceType)
            VALUES(@a,@k,@p,@f,N'NEW',N'AUTHORIZED',N'00000000-0000-0000-0000-000000000012',SYSUTCDATETIME(),@d,N'SPEC012 synthetic',N'ENTRY');
            """,new SqlParameter("@a",android),new SqlParameter("@k",id.KeyId),new SqlParameter("@p",id.PublicKey),new SqlParameter("@f",id.Fingerprint),new SqlParameter("@d",device));
    }
    private static async Task Atomicity()
    {
        var android=Android();using var a=new Identity();using var b=new Identity();var original=await Register(android,a);
        await Sql($"CREATE TRIGGER [{_schema}].[SPEC012_RejectOutbox] ON {Q("KioskDeviceNotificationOutbox")} AFTER INSERT AS THROW 50190,'SYNTHETIC_FAILURE',1;");
        var rejected=false;try{await Register(android,b);}catch(SqlException ex)when(ex.Number==50190){rejected=true;}
        await Sql($"DROP TRIGGER [{_schema}].[SPEC012_RejectOutbox]");
        Check(rejected,"Failure not raised");
        var after=await Register(android,a);Check(after.Outcome=="ALREADY_PENDING"&&after.Id==original.Id,"Partial commit");
        Pass("rollback-candidata-sustitucion-outbox");
    }
    private static async Task ReplayQuotaAndPurge()
    {
        using var id=new Identity();var nonce=SHA256.HashData(Guid.NewGuid().ToByteArray());
        Check(await Protect(id,nonce)=="ACCEPTED"&&await Protect(id,nonce)=="REPLAY","Replay after reconnect");
        using var quotaIdentity=new Identity();
        var accepted=Convert.ToInt32(await Sql($"""
            DECLARE @results table(Outcome varchar(20),RetryAfterSeconds int);
            DECLARE @n int=0,@signed datetimeoffset(7),@nonce binary(32);
            WHILE @n<11 BEGIN
              SET @signed=SYSUTCDATETIME();SET @nonce=HASHBYTES('SHA2_256',CONVERT(varbinary(16),NEWID()));
              INSERT @results EXEC {Q("KioskDeviceRequest_Protect")} @Fingerprint=@f,@NonceHash=@nonce,@SignedAtUtc=@signed,@Operation=N'PREREGISTER';SET @n+=1;
            END;
            SELECT CASE WHEN SUM(CASE WHEN Outcome='ACCEPTED' THEN 1 ELSE 0 END)=10 AND SUM(CASE WHEN Outcome='THROTTLED' THEN 1 ELSE 0 END)=1 THEN 1 ELSE 0 END FROM @results;
            """,new SqlParameter("@f",quotaIdentity.Fingerprint)));
        Check(accepted==1,"Quota ten plus one single roundtrip");
        Pass("nonce-durable-y-cuota-diez-por-huella");
        using var other=new Identity();
        await Sql($"""
            DELETE FROM {Q("KioskDeviceRequestRateWindow")} WHERE PartitionKind='GLOBAL';
            DECLARE @now datetime2=SYSUTCDATETIME();
            INSERT {Q("KioskDeviceRequestRateWindow")} VALUES('GLOBAL',HASHBYTES('SHA2_256',CONVERT(varbinary(max),'GLOBAL')),
             DATEADD(minute,DATEDIFF(minute,CONVERT(datetime2,'20000101'),@now),CONVERT(datetime2,'20000101')),999);
            INSERT {Q("KioskDeviceRequestNonce")} VALUES(@f,CONVERT(binary(32),1),DATEADD(minute,-20,@now),DATEADD(minute,-10,@now));
            INSERT {Q("KioskDeviceRequestNonce")} VALUES(@f,CONVERT(binary(32),2),@now,DATEADD(minute,3,@now));
            """,new SqlParameter("@f",other.Fingerprint));
        Check(await Protect(other,SHA256.HashData(Guid.NewGuid().ToByteArray()))=="ACCEPTED","Global999");
        Check(await Protect(other,SHA256.HashData(Guid.NewGuid().ToByteArray()))=="THROTTLED","Global1000");
        Check(Convert.ToInt32(await Sql($"SELECT COUNT(*) FROM {Q("KioskDeviceRequestNonce")} WHERE KeyFingerprint=@f AND NonceHash=CONVERT(binary(32),1)",new SqlParameter("@f",other.Fingerprint)))==0,"Expired not purged");
        Check(Convert.ToInt32(await Sql($"SELECT COUNT(*) FROM {Q("KioskDeviceRequestNonce")} WHERE KeyFingerprint=@f AND NonceHash=CONVERT(binary(32),2)",new SqlParameter("@f",other.Fingerprint)))==1,"Valid nonce purged");
        Pass("cuota-global-mil-y-purga-solo-expirados");
    }
}
