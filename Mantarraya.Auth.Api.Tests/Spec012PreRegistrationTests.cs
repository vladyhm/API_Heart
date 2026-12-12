using Mantarraya.Auth.Api.Controllers.Turnno;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Mvc;
using static Spec012TestFixtures;

internal static class Spec012PreRegistrationTests
{
    internal static IEnumerable<(string Name,Action Test)> All =>
    [
        ("Spec012 preregistro anónimo exige proof y no consulta ni autoriza KioskDevice",Anonymous),
        ("Spec012 preregistro mapea idempotencia historial y conflictos sin reintento oculto",Outcomes)
    ];
    private sealed class Registration:IKioskDeviceRegistrationRepository
    {
        internal int Calls;
        internal KioskDevicePreRegistrationResult Result=new(){Outcome="PENDING_CREATED",RequestId=Guid.NewGuid(),RequestStatus="PENDING",RequestType="NEW"};
        public Task<KioskDevicePreRegistrationResult> PreRegisterAsync(KioskDevicePublicIdentity identity,CancellationToken ct){Calls++;return Task.FromResult(Result);}
    }
    private static void Anonymous()
    {
        using var id=new Identity();var clock=new Clock();var registrations=new Registration();var devices=new Devices();var protection=new Protection();
        var context=id.Context(clock,path:RegistrationPath);context.User=new();
        var controller=new KioskDevicesController(new(clock),protection,devices,registrations){ControllerContext=new(){HttpContext=context}};
        var result=(ObjectResult)controller.PreRegisterDevice(default).GetAwaiter().GetResult();
        Check(result.StatusCode==201&&registrations.Calls==1&&devices.Calls==0,"Preregistro necesitó sesión o consultó permiso.");
        context=id.Context(clock,path:RegistrationPath);context.Request.Headers.Remove(TurnnoDeviceRequestSignatureValidator.SignatureHeader);
        controller.ControllerContext=new(){HttpContext=context};
        Check(((ObjectResult)controller.PreRegisterDevice(default).GetAwaiter().GetResult()).StatusCode==403&&registrations.Calls==1,"Prueba inválida persistió.");
    }
    private static void Outcomes()
    {
        using var id=new Identity();var clock=new Clock();var registrations=new Registration();
        foreach(var (outcome,http) in new[]{("ALREADY_PENDING",200),("ALREADY_AUTHORIZED",200),("REQUEST_SUPERSEDED",200),
            ("REQUEST_NOT_CURRENT",409),("IDENTITY_CONFLICT",409),("CONCURRENT_CHANGE",409),("unknown",503)})
        {
            registrations.Result.Outcome=outcome;
            var controller=new KioskDevicesController(new(clock),new Protection(),new Devices(),registrations)
            {ControllerContext=new(){HttpContext=id.Context(clock,path:RegistrationPath)}};
            Check(((ObjectResult)controller.PreRegisterDevice(default).GetAwaiter().GetResult()).StatusCode==http,"Resultado incorrecto.");
        }
    }
}
