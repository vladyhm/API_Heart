using System.Data;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.Data.SqlClient;
using static Spec012TestFixtures;

// Operador de fixtures AUTH-012-009/011. No cambia usuarios/kioscos originales ni envía email/push.
internal static class Spec012RemoteSmoke
{
    internal static bool CleanupNeedsAttention{get;private set;}
    private const string Root="https://mantarraya-auth-api-test-h0h3aqepcjfpg5gv.canadacentral-01.azurewebsites.net";
    private static readonly Guid App=Guid.Parse("9CEDF724-D6FE-F011-832E-0022487BBE5D");
    private sealed class Device:IDisposable
    {
        internal readonly string Android=Guid.NewGuid().ToString("N")[..16],KeyId=Guid.NewGuid().ToString("D");
        internal readonly ECDsa Key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        internal byte[] Public=>Key.ExportSubjectPublicKeyInfo();
        internal string Fingerprint=>Convert.ToHexString(SHA256.HashData(Public)).ToLowerInvariant();
        internal byte[] Body(string? android=null)=>JsonSerializer.SerializeToUtf8Bytes(new{androidId=android??Android,deviceKeyId=KeyId,publicKeyBase64=Convert.ToBase64String(Public),keyFingerprintSha256=Fingerprint});
        internal HttpRequestMessage Request(string path,string? bearer=null,string? android=null,string? nonce=null,DateTimeOffset? at=null)
        {
            var bytes=Body(android);var now=at??DateTimeOffset.UtcNow;nonce??=Guid.NewGuid().ToString("D");
            var canonical=TurnnoDeviceRequestSignatureValidator.CanonicalPayload("POST",path,Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),nonce,now);
            var request=new HttpRequestMessage(HttpMethod.Post,path){Content=new ByteArrayContent(bytes)};request.Content.Headers.ContentType=new("application/json");
            request.Headers.Add(TurnnoDeviceRequestSignatureValidator.DeviceKeyIdHeader,KeyId);request.Headers.Add(TurnnoDeviceRequestSignatureValidator.NonceHeader,nonce);
            request.Headers.Add(TurnnoDeviceRequestSignatureValidator.TimeHeader,now.ToString("O",System.Globalization.CultureInfo.InvariantCulture));
            request.Headers.Add(TurnnoDeviceRequestSignatureValidator.SignatureHeader,Convert.ToBase64String(Key.SignData(Encoding.UTF8.GetBytes(canonical),HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation)));
            if(bearer is not null)request.Headers.Authorization=new("Bearer",bearer);return request;
        }
        public void Dispose()=>Key.Dispose();
    }
    internal static async Task<int> RunAsync(string configuration)
    {
        var userName="spec012-qa-"+Guid.NewGuid().ToString("N")[..12];Guid? subject=null,seedRequest=null;string? androidCreated=null;
        var password=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));var requests=new List<Guid>();var success=false;
        using var client=new HttpClient{BaseAddress=new(Root),Timeout=TimeSpan.FromSeconds(25)};
        try
        {
            using var guard=await client.PostAsync("/api/Auth/register",Json(new{UserName="spec012-guard-probe",Email="spec012-guard-probe@example.invalid",Password="synthetic-not-a-user",RoleName=" SysAdmin ",ApplicationCode="SPEC012_GUARD_PROBE_DO_NOT_CREATE"}));
            Check(guard.StatusCode==HttpStatusCode.Forbidden&&(await guard.Content.ReadAsStringAsync()).Contains("ROLE_NOT_PUBLICLY_ASSIGNABLE"),"GUARD_NOT_DEPLOYED_NO_ROLE_PROVISION");
            Console.WriteLine("SPEC012_REMOTE_GUARD_VERIFIED before-role-or-user-write");
            await using(var c=Spec012SqlValidation.Connection(configuration))
            {
                await c.OpenAsync();await using var tx=(SqlTransaction)await c.BeginTransactionAsync();
                await c.ExecuteAsync(File.ReadAllText("API/DataBase/security/015_SPEC012_SysAdminRole.sql"),transaction:tx,commandTimeout:15);
                var (hash,salt)=new PasswordHasher().HashPassword(password);
                await c.ExecuteAsync("[security].[User_Create]",new{UserName=userName,Email=userName+"@example.invalid",Name="SPEC012 synthetic QA",Phone=(string?)null,CompanyId=(int?)null,PasswordHash=hash,PasswordSalt=salt,ApplicationId=App},tx,commandType:CommandType.StoredProcedure);
                subject=await c.QuerySingleAsync<Guid>("SELECT Id FROM security.Users WHERE UserName=@u AND Email=@e",new{u=userName,e=userName+"@example.invalid"},tx);
                await c.ExecuteAsync("UPDATE security.Users SET EmailActivated=1,EmailActivatedAt=SYSUTCDATETIME(),SalesActivationStatus=1,SalesActivatedAt=SYSUTCDATETIME() WHERE Id=@id AND UserName=@u",new{id=subject,u=userName},tx);
                await c.ExecuteAsync("[security].[User_AssignRole]",new{UserName=userName,RoleName="SysAdmin",ApplicationId=App},tx,commandType:CommandType.StoredProcedure);
                await tx.CommitAsync();
            }
            Console.WriteLine("SPEC012_SYNTHETIC_ACCOUNT_CREATED "+JsonSerializer.Serialize(new{UserName=userName,UserId=subject,Role="SysAdmin",scope="TURNNO only; password memory-only; no-real-email"}));
            using var login=await client.PostAsync("/api/Auth/login",Json(new{UserName=userName,Password=password,ApplicationCode="TURNNO"}));
            Check(login.StatusCode==HttpStatusCode.OK,"SYNTHETIC_LOGIN_FAILED_HTTP_"+(int)login.StatusCode);
            using var logged=JsonDocument.Parse(await login.Content.ReadAsStringAsync());var bearer=logged.RootElement.GetProperty("accessToken").GetString()!;
            using var seed=new Device();using var original=new Device();using var replacement=new Device();
            await using(var c=Spec012SqlValidation.Connection(configuration))
            {
                await c.OpenAsync();
                var conflicts=await c.QuerySingleAsync<int>("SELECT (SELECT COUNT(*) FROM TURNNO.KioskDevice WHERE AndroidId IN(@a,@b) OR DeviceKeyId IN(@k,@l,@m))+(SELECT COUNT(*) FROM TURNNO.KioskDevicePreRegistration WHERE AndroidId IN(@a,@b) OR DeviceKeyId IN(@k,@l,@m))",new{a=seed.Android,b=original.Android,k=seed.KeyId,l=original.KeyId,m=replacement.KeyId});
                Check(conflicts==0,"SYNTHETIC_IDENTITY_COLLISION");
                var r=await c.QuerySingleAsync<KioskDevicePreRegistrationResult>("[TURNNO].[KioskDevice_PreRegister]",new{AndroidId=seed.Android,DeviceKeyId=seed.KeyId,PublicKey=seed.Public,Fingerprint=seed.Fingerprint},commandType:CommandType.StoredProcedure);
                Check(r.Outcome=="PENDING_CREATED"&&r.RequestId.HasValue,"SEED_NOT_NEW");seedRequest=r.RequestId;requests.Add(seedRequest!.Value);
            }
            using(var query=new HttpRequestMessage(HttpMethod.Get,RegistrationPath+"?androidId="+seed.Android))
            {
                query.Headers.Authorization=new("Bearer",bearer);using var result=await client.SendAsync(query);
                Check(result.StatusCode==HttpStatusCode.OK,"PENDING_CATALOG_HTTP_"+(int)result.StatusCode);
                using var json=JsonDocument.Parse(await result.Content.ReadAsStringAsync());
                Check(json.RootElement.GetProperty("items").EnumerateArray().Any(x=>x.GetProperty("requestId").GetGuid()==seedRequest),"TURNNO_CONNECTION_NOT_PROVEN_BY_OWN_FIXTURE");
            }
            Console.WriteLine("PASS Spec012 remote Auth-and-TURNNO-own-fixture-routing-and-SysAdmin-catalog");
            async Task<(HttpStatusCode Http,string Code,Guid? Id)> Proof(Device d,string path,string? token=null,string? android=null,string? nonce=null,DateTimeOffset? at=null)
            {
                using var request=d.Request(path,token,android,nonce,at);using var result=await client.SendAsync(request);using var json=JsonDocument.Parse(await result.Content.ReadAsStringAsync());
                var code=json.RootElement.TryGetProperty("outcome",out var outcome)?outcome.GetString()!:json.RootElement.GetProperty("reason").GetString()!;
                var id=json.RootElement.TryGetProperty("requestId",out var reference)&&reference.ValueKind==JsonValueKind.String?reference.GetGuid():(Guid?)null;
                return(result.StatusCode,code,id);
            }
            var prereg=await Proof(original,RegistrationPath);Check(prereg.Http==HttpStatusCode.Created&&prereg.Code=="PENDING_CREATED"&&prereg.Id.HasValue,"ANONYMOUS_PREREGISTRATION_FAILED");
            requests.Add(prereg.Id!.Value);androidCreated=original.Android;
            Check((await Proof(original,ValidationPath,bearer)).Code=="DEVICE_PENDING","PENDING_NOT_BLOCKED");
            var duplicate=await Proof(original,RegistrationPath);Check(duplicate.Code=="ALREADY_PENDING"&&duplicate.Id==prereg.Id,"REMOTE_DUPLICATE");
            async Task<string> Authorize(Guid id,bool update=false,bool relink=false)
            {
                using var request=new HttpRequestMessage(HttpMethod.Post,RegistrationPath+$"/{id:D}/authorization"){
                    Content=update?Json(new{allowDeviceKeyRelink=relink}):Json(new{displayName="SPEC012 synthetic QA",deviceAttendanceType="ENTRY",allowDeviceKeyRelink=false})};request.Headers.Authorization=new("Bearer",bearer);
                using var result=await client.SendAsync(request);using var json=JsonDocument.Parse(await result.Content.ReadAsStringAsync());
                return json.RootElement.TryGetProperty("outcome",out var o)?o.GetString()!:json.RootElement.GetProperty("reason").GetString()!;
            }
            var approvals=await Task.WhenAll(Authorize(prereg.Id.Value),Authorize(prereg.Id.Value));
            Check(approvals.Count(x=>x=="AUTHORIZED")==1&&approvals.Count(x=>x=="ALREADY_AUTHORIZED")==1,"REMOTE_CONCURRENT_APPROVAL");
            Check((await Proof(original,ValidationPath,bearer)).Code=="AUTHORIZED","REMOTE_VALIDATION_FAILED");
            Check((await Proof(original,RegistrationPath)).Code=="ALREADY_AUTHORIZED","AUTHORIZED_REREGISTERED");
            var update=await Proof(replacement,RegistrationPath,android:original.Android);Check(update.Code=="PENDING_CREATED"&&update.Id.HasValue,"UPDATE_NOT_PENDING");requests.Add(update.Id!.Value);
            Check((await Proof(original,ValidationPath,bearer)).Code=="AUTHORIZED","PENDING_REPLACED_CURRENT_KEY");
            Check(await Authorize(update.Id.Value,true)=="RELINK_CONFIRMATION_REQUIRED","IMPLICIT_RELINK");
            Check(await Authorize(update.Id.Value,true,true)=="AUTHORIZED","UPDATE_APPROVAL_FAILED");
            Check((await Proof(original,ValidationPath,bearer)).Code=="REQUEST_NOT_CURRENT","HISTORICAL_KEY_AUTHORIZED");
            var nonce=Guid.NewGuid().ToString("D");var at=DateTimeOffset.UtcNow;
            Check((await Proof(replacement,ValidationPath,bearer,original.Android,nonce,at)).Code=="AUTHORIZED","NEW_KEY_NOT_AUTHORIZED");
            Check((await Proof(replacement,ValidationPath,bearer,original.Android,nonce,at)).Code=="DEVICE_NONCE_REPLAYED","REMOTE_REPLAY_ACCEPTED");
            await using(var c=Spec012SqlValidation.Connection(configuration))
            {
                await c.OpenAsync();var applied=await c.QuerySingleAsync<int>("SELECT COUNT(*) FROM TURNNO.KioskDevicePreRegistration WHERE PreRegistrationId IN @ids AND Status=N'AUTHORIZED' AND AuthorizedBySubject=@subject AND AuthorizedAtUtc IS NOT NULL",new{ids=new[]{prereg.Id.Value,update.Id.Value},subject=subject!.Value.ToString("D")});
                Check(applied==2,"AUDIT_NOT_FROM_AUTHENTICATED_SUBJECT");
            }
            Console.WriteLine("PASS Spec012 remote anonymous-dedupe-concurrent-NEW-UPDATE-relink-active-key-audit-and-replay no-Face-camera-push");success=true;return 0;
        }
        catch(SqlException ex){Console.WriteLine($"SPEC012_REMOTE_SMOKE_FAILED SQL_NUMBER={ex.Number} LINE={ex.LineNumber}");return 2;}
        catch(Exception ex){Console.WriteLine("SPEC012_REMOTE_SMOKE_FAILED TYPE="+ex.GetType().Name+(ex is InvalidOperationException?" ASSERT="+ex.Message:""));return 2;}
        finally
        {
            password="";
            if(subject.HasValue)
            {
                try
                {
                    await using var c=Spec012SqlValidation.Connection(configuration);await c.OpenAsync();
                    await using var tx=(SqlTransaction)await c.BeginTransactionAsync();
                    if(requests.Count>0)
                    {
                        await c.ExecuteAsync("DELETE d FROM TURNNO.KioskDeviceNotificationDelivery d JOIN TURNNO.KioskDeviceNotificationOutbox o ON o.EventId=d.EventId WHERE o.PreRegistrationId IN @ids;DELETE FROM TURNNO.KioskDeviceNotificationOutbox WHERE PreRegistrationId IN @ids",new{ids=requests.ToArray()},tx);
                        if(seedRequest.HasValue)await c.ExecuteAsync("DELETE FROM TURNNO.KioskDevicePreRegistration WHERE PreRegistrationId=@id AND AndroidId<>@created AND Status=N'PENDING'",new{id=seedRequest,created=androidCreated??""},tx);
                    }
                    if(androidCreated is not null)await c.ExecuteAsync("UPDATE TURNNO.KioskDevice SET Status=N'REVOKED',RevokedAtUtc=SYSUTCDATETIME() WHERE AndroidId=@a AND DisplayName=N'SPEC012 synthetic QA' AND RegisteredBySubject=@s",new{a=androidCreated,s=subject.Value.ToString("D")},tx);
                    await c.ExecuteAsync("UPDATE security.Users SET IsActive=0 WHERE Id=@id AND UserName=@u;DELETE FROM security.UserRoles WHERE UserId=@id AND ApplicationId=@app;UPDATE security.RefreshTokens SET RevokedAt=COALESCE(RevokedAt,SYSUTCDATETIME()) WHERE UserId=@id AND ApplicationId=@app",new{id=subject,u=userName,app=App},tx);
                    await tx.CommitAsync();Console.WriteLine("SPEC012_REMOTE_OWN_FIXTURES_SECURED account-disabled roles-removed tokens-revoked own-kiosk-revoked audit-retained own-outbox-cleaned original-records-untouched success="+success);
                }
                catch(Exception ex){CleanupNeedsAttention=true;Console.WriteLine("SPEC012_REMOTE_CLEANUP_REQUIRES_ATTENTION TYPE="+ex.GetType().Name);}
            }
        }
    }
    private static StringContent Json(object value)=>new(JsonSerializer.Serialize(value),Encoding.UTF8,"application/json");
}
