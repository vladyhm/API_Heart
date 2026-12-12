using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Mantarraya.Auth.Api.Controllers.Turnno;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using static Spec012TestFixtures;

// Kestrel loopback efímero + repositorios en memoria. No arranca Program productivo/worker/secretos/SQL.
internal static class Spec012EndToEndTests
{
    public sealed class Authentication(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder):AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var bearer=Request.Headers.Authorization.ToString();
            return Task.FromResult(bearer is "Bearer ADMIN" or "Bearer SysAdmin"
                ?AuthenticateResult.Success(new AuthenticationTicket(Member(role:bearer[7..]),Scheme.Name)):AuthenticateResult.NoResult());
        }
    }
    private sealed class Store(Devices devices,Identity id):IKioskDeviceRegistrationRepository,IKioskAdministrationAccess,IKioskDeviceAdministrationRepository
    {
        internal Guid RequestId=Guid.NewGuid();internal int Registrations,Approvals;
        public Task<bool> CheckAsync(Guid subject,CancellationToken ct)=>Task.FromResult(true);
        public Task<KioskDevicePreRegistrationResult> PreRegisterAsync(KioskDevicePublicIdentity identity,CancellationToken ct)
        {
            Registrations++;devices.State=new(){AndroidId=id.AndroidId,DeviceKeyId=id.KeyId,PublicKey=id.PublicKey,KeyFingerprint=id.Fingerprint,CandidateStatus="PENDING"};
            return Task.FromResult(new KioskDevicePreRegistrationResult{Outcome="PENDING_CREATED",RequestId=RequestId,RequestType="NEW",RequestStatus="PENDING"});
        }
        public Task<KioskPendingPage> PendingAsync(KioskPendingQuery query,CancellationToken ct)=>Task.FromResult(new KioskPendingPage([],query.PageNumber,query.PageSize,0));
        public Task<KioskDeviceAdministrativeResult> AuthorizeAsync(Guid request,Guid subject,KioskDeviceAuthorizationRequest body,CancellationToken ct)
        {
            Approvals++;devices.State!.KioskDeviceId=12;devices.State.Status="ACTIVE";
            return Task.FromResult(new KioskDeviceAdministrativeResult{Outcome="AUTHORIZED",RequestId=request,KioskDeviceId="12"});
        }
    }
    internal static async Task<int> RunAsync()
    {
        try
        {
            using var identity=new Identity();var clock=new Clock();var devices=new Devices();var store=new Store(devices,identity);
            var builder=WebApplication.CreateSlimBuilder();builder.Configuration.Sources.Clear();builder.Configuration.AddInMemoryCollection();builder.Logging.ClearProviders();builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddControllers().AddApplicationPart(typeof(KioskDevicesController).Assembly);
            builder.Services.AddAuthentication("Synthetic").AddScheme<AuthenticationSchemeOptions,Authentication>("Synthetic",_=>{});
            builder.Services.AddAuthorization(RagTurnnoAccessPolicy.Configure);
            builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler,KioskDeviceAuthorizationResultHandler>();
            builder.Services.AddSingleton<TimeProvider>(clock);builder.Services.AddSingleton<KioskDeviceProofValidator>();builder.Services.AddSingleton<KioskDeviceRequestLimits>();
            builder.Services.AddSingleton<IKioskDeviceProtectionRepository>(new Protection());builder.Services.AddSingleton<IKioskDeviceAuthorizationRepository>(devices);
            builder.Services.AddSingleton<IKioskDeviceRegistrationRepository>(store);builder.Services.AddSingleton<IKioskAdministrationAccess>(store);builder.Services.AddSingleton<IKioskDeviceAdministrationRepository>(store);
            await using var app=builder.Build();app.UseAuthentication();app.UseMiddleware<KioskDeviceRequestLimitsMiddleware>();app.UseAuthorization();app.MapControllers();await app.StartAsync();
            using var client=new HttpClient{BaseAddress=new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single())};
            async Task<HttpResponseMessage> Proof(string path,string? role=null,string? nonce=null)
            {
                var context=identity.Context(clock,path:path,nonce:nonce);using var request=new HttpRequestMessage(HttpMethod.Post,path){Content=new ByteArrayContent(identity.Body)};
                request.Content.Headers.ContentType=new("application/json");
                foreach(var h in context.Request.Headers)request.Headers.TryAddWithoutValidation(h.Key,h.Value.ToArray());
                if(role is not null)request.Headers.Authorization=new("Bearer",role);
                return await client.SendAsync(request);
            }
            using(var denied=await client.GetAsync(RegistrationPath))Check(denied.StatusCode==HttpStatusCode.Unauthorized,"Anonymous list allowed");
            using(var prereg=await Proof(RegistrationPath))Check(prereg.StatusCode==HttpStatusCode.Created,"Anonymous preregistration HTTP");
            var nonce=Guid.NewGuid().ToString("D");
            using(var pending=await Proof(ValidationPath,"ADMIN",nonce))
                Check(pending.StatusCode==HttpStatusCode.Forbidden&&(await pending.Content.ReadAsStringAsync()).Contains("DEVICE_PENDING"),"Pending accepted");
            using(var replay=await Proof(ValidationPath,"ADMIN",nonce))Check((await replay.Content.ReadAsStringAsync()).Contains("DEVICE_NONCE_REPLAYED"),"Replay over middleware");
            var route=RegistrationPath+$"/{store.RequestId:D}/authorization";
            async Task<HttpResponseMessage> Authorize(string role,string body)
            {
                using var request=new HttpRequestMessage(HttpMethod.Post,route){Content=new StringContent(body,System.Text.Encoding.UTF8,"application/json")};request.Headers.Authorization=new("Bearer",role);return await client.SendAsync(request);
            }
            using(var forbidden=await Authorize("ADMIN","{}"))Check(forbidden.StatusCode==HttpStatusCode.Forbidden&&store.Approvals==0,"ADMIN approved");
            using(var spoof=await Authorize("SysAdmin","{\"displayName\":\"Synthetic\",\"deviceAttendanceType\":\"ENTRY\",\"authorizedBySubject\":\"spoof\"}"))Check(spoof.StatusCode==HttpStatusCode.BadRequest&&store.Approvals==0,"Client administrator field accepted");
            using(var approved=await Authorize("SysAdmin","{\"displayName\":\"Synthetic\",\"deviceAttendanceType\":\"ENTRY\"}"))Check(approved.StatusCode==HttpStatusCode.OK&&store.Approvals==1,"SysAdmin HTTP approval");
            using(var valid=await Proof(ValidationPath,"ADMIN"))Check(valid.StatusCode==HttpStatusCode.OK&&(await valid.Content.ReadAsStringAsync()).Contains("AUTHORIZED"),"Authorized identity rejected");
            Check(store.Registrations==1,"Validation preregistered");
            await app.StopAsync();Console.WriteLine("SPEC012_HTTP_SYNTHETIC_PASSED checks=8 loopback-only repositories-in-memory no-SQL-FCM-Azure-camera");return 0;
        }
        catch(Exception ex){Console.WriteLine("SPEC012_HTTP_SYNTHETIC_FAILED TYPE="+ex.GetType().Name+(ex is InvalidOperationException?" ASSERT="+ex.Message:""));return 2;}
    }
}
