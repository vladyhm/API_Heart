using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.Extensions.Configuration;
using static Spec012TestFixtures;

internal static class Spec012NotificationTests
{
    internal static IEnumerable<(string Name,Action Test)> All=>[
        ("Spec012 worker revalida destinatario y no envía al perder rol/token",()=>Eligibility().GetAwaiter().GetResult()),
        ("Spec012 worker no reserva cola paralela ni transmite vencido",()=>BudgetAndConcurrency().GetAwaiter().GetResult()),
        ("Spec012 worker separa caída de catálogo del transporte y conserva lease",()=>Failures().GetAwaiter().GetResult()),
        ("Spec012 transporte reutilizado conserva avisos anteriores y limita payload",()=>Payload().GetAwaiter().GetResult())];
    private sealed class Queue:IKioskDeviceNotificationRepository
    {
        internal KioskNotificationWork? Work;internal int Claims;internal string? Result,Error;internal int Recorded;
        public Task<KioskNotificationWork?> ClaimAsync(Guid lease,CancellationToken ct){Claims++;var w=Work;Work=null;return Task.FromResult(w);}
        public Task RecordRecipientsAsync(KioskNotificationWork work,IReadOnlyList<KioskNotificationRecipient> recipients,string result,string? error,CancellationToken ct){Result=result;Error=error;Recorded=recipients.Count;return Task.CompletedTask;}
        public Task CompleteAsync(KioskNotificationWork work,string result,string? error,CancellationToken ct){Result=result;Error=error;return Task.CompletedTask;}
    }
    private sealed class Recipients:IKioskNotificationRecipientsRepository
    {
        internal IReadOnlyList<KioskNotificationRecipient> Items=[];internal Action? After;internal bool Throw;
        public Task<IReadOnlyList<KioskNotificationRecipient>> GetAsync(CancellationToken ct){After?.Invoke();if(Throw)throw new Exception("SYNTHETIC_SECRET_NOT_LOGGED");return Task.FromResult(Items);}
    }
    private sealed class Transport:IKioskNotificationTransport
    {
        internal int Calls;internal TaskCompletionSource<string>? Pending;internal bool Throw;
        public Task<string> SendAsync(string token,KioskNotificationWork work,CancellationToken ct){Calls++;if(Throw)throw new Exception("SYNTHETIC_TOKEN_NOT_LOGGED");return Pending?.Task??Task.FromResult("SENT");}
    }
    private static KioskNotificationRecipient Recipient()=>new(){UserId=Guid.NewGuid(),DeviceRegistrationId=12,PushToken="synthetic-token"};
    private static KioskNotificationWork Work(Clock clock,KioskNotificationRecipient? r=null)=>new(){Kind=r is null?"DISCOVERY":"DELIVERY",EventId=Guid.NewGuid(),RequestId=Guid.NewGuid(),RequestType="NEW",LeaseId=Guid.NewGuid(),LeaseUntilUtc=clock.Now.AddSeconds(60).UtcDateTime,DeadlineUtc=clock.Now.AddSeconds(20).UtcDateTime,UserId=r?.UserId,DeviceRegistrationId=r?.DeviceRegistrationId,TokenDigest=r?.Digest};
    private static async Task Eligibility()
    {
        var clock=new Clock();var r=Recipient();var q=new Queue{Work=Work(clock,r)};var targets=new Recipients();var transport=new Transport();
        await new KioskNotificationProcessor(q,targets,transport,clock).RunOneAsync(default);
        Check(transport.Calls==0&&q.Result=="SKIPPED"&&q.Error=="RECIPIENT_INELIGIBLE","Lost role got FCM");
        q.Work=Work(clock,r);targets.Items=[new(){UserId=r.UserId,DeviceRegistrationId=r.DeviceRegistrationId,PushToken="rotated-synthetic"}];
        await new KioskNotificationProcessor(q,targets,transport,clock).RunOneAsync(default);Check(transport.Calls==0,"Token changed");
        q.Work=Work(clock);await new KioskNotificationProcessor(q,targets,transport,clock).RunOneAsync(default);
        Check(q.Result=="DISCOVERED"&&q.Recorded==1&&transport.Calls==0,"Discovery sent directly");
    }
    private static async Task BudgetAndConcurrency()
    {
        var clock=new Clock();var r=Recipient();var q=new Queue{Work=Work(clock,r)};var targets=new Recipients{Items=[r]};var t=new Transport{Pending=new(TaskCreationOptions.RunContinuationsAsynchronously)};
        var processor=new KioskNotificationProcessor(q,targets,t,clock);var first=processor.RunOneAsync(default);
        Check(t.Calls==1&&!first.IsCompleted,"Transport did not wait");
        Check(!await processor.RunOneAsync(default)&&q.Claims==1,"Reserved second work while transport active");
        t.Pending.SetResult("SENT");await first;Check(q.Result=="SENT","Delivery result");
        q.Work=Work(clock,r);targets.After=()=>clock.Now=clock.Now.AddSeconds(21);t.Pending=null;
        await processor.RunOneAsync(default);Check(t.Calls==1,"FCM started after deadline");
    }
    private static async Task Failures()
    {
        var clock=new Clock();var q=new Queue{Work=Work(clock)};var targets=new Recipients{Throw=true};var t=new Transport();var processor=new KioskNotificationProcessor(q,targets,t,clock);
        await processor.RunOneAsync(default);Check(q.Result=="TRANSIENT_FAILURE"&&q.Error=="CATALOG_UNAVAILABLE","Discovery error leaked");
        var r=Recipient();q.Work=Work(clock,r);targets.Throw=false;targets.Items=[r];t.Throw=true;
        await processor.RunOneAsync(default);Check(q.Result=="RETRY"&&q.Error=="TRANSPORT_UNAVAILABLE","FCM error leaked");
    }
    private sealed class HttpDouble:HttpMessageHandler
    {
        internal readonly List<string> Messages=[];internal bool Reject;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            if(request.RequestUri!.Host=="oauth.example.invalid")return new(System.Net.HttpStatusCode.OK){Content=new StringContent("{\"access_token\":\"synthetic\",\"expires_in\":3600}")};
            Messages.Add(await request.Content!.ReadAsStringAsync(ct));
            return new(Reject?System.Net.HttpStatusCode.BadRequest:System.Net.HttpStatusCode.OK){Content=new StringContent(Reject?"{\"error\":{\"details\":[{\"errorCode\":\"UNREGISTERED\"}]}}":"{}")};
        }
    }
    private static async Task Payload()
    {
        using var rsa=System.Security.Cryptography.RSA.Create(2048);var handler=new HttpDouble();using var http=new HttpClient(handler);
        var account=System.Text.Json.JsonSerializer.Serialize(new{project_id="synthetic-project",private_key=rsa.ExportPkcs8PrivateKeyPem(),client_email="synthetic@example.invalid",token_uri="https://oauth.example.invalid/token"});
        var config=new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
            ["Firebase:ServiceAccountJson"]=account,["Firebase:DefaultNotificationTitle"]="Existing title"}).Build();
        var firebase=new FirebasePushNotificationService(http,config);var work=Work(new Clock());
        Check(await new KioskFirebaseTransport(firebase).SendAsync("synthetic-token",work,default)=="SENT","Synthetic transport failed");
        using(var json=System.Text.Json.JsonDocument.Parse(handler.Messages[0]))
        {
            var message=json.RootElement.GetProperty("message");var data=message.GetProperty("data");
            Check(data.GetProperty("requestId").GetString()==work.RequestId.ToString("D")&&data.GetProperty("requestType").GetString()=="NEW"&&data.EnumerateObject().Count()==4,"Payload leaked/excluded reference");
            Check(message.GetProperty("notification").GetProperty("title").GetString()=="TURNNO","Kiosk title");
        }
        await firebase.SendToUserDevicesAsync(["synthetic-token"],"Existing text",default);
        using(var json=System.Text.Json.JsonDocument.Parse(handler.Messages[1]))
        {
            var message=json.RootElement.GetProperty("message");
            Check(!message.TryGetProperty("data",out _)&&message.GetProperty("notification").GetProperty("title").GetString()=="Existing title","Prior notifications changed");
        }
        handler.Reject=true;Check(await new KioskFirebaseTransport(firebase).SendAsync("synthetic-token",work,default)=="FAILED","Permanent token failure retried");
    }
}
