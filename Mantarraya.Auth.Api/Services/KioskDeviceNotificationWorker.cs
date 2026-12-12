using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;

namespace Mantarraya.Auth.Api.Services;
public interface IKioskNotificationTransport
{
    Task<string> SendAsync(string token,KioskNotificationWork work,CancellationToken ct);
}
public sealed class KioskFirebaseTransport(FirebasePushNotificationService firebase):IKioskNotificationTransport
{
    public async Task<string> SendAsync(string token,KioskNotificationWork work,CancellationToken ct)
    {
        var result=await firebase.SendToUserDevicesAsync([token],$"Solicitud de kiosko {work.RequestType}. Referencia: {work.RequestId:D}",ct,
            new(work.EventId,work.RequestId,work.RequestType));
        if(result.SuccessCount==1)return "SENT";
        // Solo se interpreta el código cerrado; nunca se registra/persiste el error FCM crudo.
        foreach(var item in result.Results)
        {
            try
            {
                using var body=System.Text.Json.JsonDocument.Parse(item.Error??"{}");
                if(body.RootElement.TryGetProperty("error",out var error)&&error.TryGetProperty("details",out var details)&&details.ValueKind==System.Text.Json.JsonValueKind.Array)
                    foreach(var detail in details.EnumerateArray())
                        if(detail.TryGetProperty("errorCode",out var code)&&code.GetString() is "UNREGISTERED" or "INVALID_ARGUMENT")return "FAILED";
            }
            catch(System.Text.Json.JsonException){ }
        }
        return "RETRY";
    }
}
/** Una iteración sin cola reservada. El presupuesto incluye catálogo/transporte/registro. */
public sealed class KioskNotificationProcessor(IKioskDeviceNotificationRepository queue,IKioskNotificationRecipientsRepository recipients,
    IKioskNotificationTransport transport,TimeProvider clock)
{
    private readonly SemaphoreSlim _single=new(1,1);
    public async Task<bool> RunOneAsync(CancellationToken stopping)
    {
        if(!await _single.WaitAsync(0,stopping))return false;
        try
        {
            var started=clock.GetTimestamp();
            var w=await queue.ClaimAsync(Guid.NewGuid(),stopping);if(w is null)return false;
            var remaining=DateTime.SpecifyKind(w.DeadlineUtc,DateTimeKind.Utc)-clock.GetUtcNow().UtcDateTime;
            // Límite monotónico conservador desde antes del claim: el desfase civil no amplía el lease.
            var monotonicRemaining=TimeSpan.FromSeconds(20)-clock.GetElapsedTime(started);
            if(monotonicRemaining<remaining)remaining=monotonicRemaining;
            if(remaining<=TimeSpan.Zero)return true;
            using var budget=CancellationTokenSource.CreateLinkedTokenSource(stopping);budget.CancelAfter(remaining>TimeSpan.FromSeconds(20)?TimeSpan.FromSeconds(20):remaining);
            var ct=budget.Token;
            try
            {
                var eligible=await recipients.GetAsync(ct);ct.ThrowIfCancellationRequested();
                if(w.Kind=="DISCOVERY")
                {
                    await queue.RecordRecipientsAsync(w,eligible,eligible.Count==0?"NO_RECIPIENTS":"DISCOVERED",eligible.Count==0?"NO_RECIPIENTS":null,ct);
                }
                else if(w.Kind=="DELIVERY")
                {
                    var target=eligible.FirstOrDefault(r=>r.UserId==w.UserId&&r.DeviceRegistrationId==w.DeviceRegistrationId&&w.TokenDigest is not null&&r.Digest.AsSpan().SequenceEqual(w.TokenDigest));
                    if(target is null)await queue.CompleteAsync(w,"SKIPPED","RECIPIENT_INELIGIBLE",ct);
                    else
                    {
                        // No se inicia FCM después del deadline aunque un doble ignore cancelación del catálogo.
                        if(clock.GetUtcNow().UtcDateTime>=DateTime.SpecifyKind(w.DeadlineUtc,DateTimeKind.Utc))return true;
                        ct.ThrowIfCancellationRequested();
                        var result=await transport.SendAsync(target.PushToken,w,ct);ct.ThrowIfCancellationRequested();
                        await queue.CompleteAsync(w,result is "SENT" or "FAILED"?result:"RETRY",result=="SENT"?null:"TRANSPORT_UNAVAILABLE",ct);
                    }
                }
            }
            catch(OperationCanceledException)when(ct.IsCancellationRequested){/* Reserva consumida; recuperación durable por lease. */}
            catch(Exception)
            {
                if(!ct.IsCancellationRequested)
                {
                    if(w.Kind=="DISCOVERY")await queue.RecordRecipientsAsync(w,[],"TRANSIENT_FAILURE","CATALOG_UNAVAILABLE",ct);
                    else await queue.CompleteAsync(w,"RETRY","TRANSPORT_UNAVAILABLE",ct);
                }
            }
            return true;
        }
        finally{_single.Release();}
    }
}
public sealed class KioskDeviceNotificationWorker(IServiceScopeFactory scopes,IConfiguration configuration,ILogger<KioskDeviceNotificationWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if(!configuration.GetValue<bool>("KioskDeviceNotifications:Enabled"))return;
        while(!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope=scopes.CreateScope();
                if(await scope.ServiceProvider.GetRequiredService<KioskNotificationProcessor>().RunOneAsync(stoppingToken))continue;
            }
            catch(OperationCanceledException)when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception){logger.LogWarning("SPEC012 worker SERVICE_UNAVAILABLE; lease preservado.");}
            try{await Task.Delay(TimeSpan.FromSeconds(15),stoppingToken);}catch(OperationCanceledException){break;}
        }
    }
}
