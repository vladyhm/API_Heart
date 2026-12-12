using Mantarraya.Auth.Api.Controllers.Turnno;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;
using Microsoft.AspNetCore.Mvc;
using static Spec012TestFixtures;

internal static class Spec012AdministrationTests
{
    internal static IEnumerable<(string Name,Action Test)> All=>[
        ("Spec012 administración exige rol exacto TURNNO y elegibilidad vigente",Access),
        ("Spec012 autorización atribuye sujeto autenticado y distingue conflictos",Approval)];
    private sealed class AccessRepo:IKioskAdministrationAccess
    {
        internal bool Allowed=true;internal int Calls;
        public Task<bool> CheckAsync(Guid subject,CancellationToken ct){Calls++;return Task.FromResult(Allowed);}
    }
    private sealed class AdminRepo:IKioskDeviceAdministrationRepository
    {
        internal int Calls;internal Guid Subject;internal string Outcome="AUTHORIZED";
        public Task<KioskPendingPage> PendingAsync(KioskPendingQuery query,CancellationToken ct){Calls++;return Task.FromResult(new KioskPendingPage([],query.PageNumber,query.PageSize,0));}
        public Task<KioskDeviceAdministrativeResult> AuthorizeAsync(Guid request,Guid subject,KioskDeviceAuthorizationRequest body,CancellationToken ct)
        {Calls++;Subject=subject;return Task.FromResult(new KioskDeviceAdministrativeResult{Outcome=Outcome});}
    }
    private static KioskDevicesController Controller(AccessRepo access,AdminRepo admin,string role="SysAdmin",string app="TURNNO")
    {
        using var id=new Identity();var clock=new Clock();var context=id.Context(clock);context.User=Member(app,role);
        return new(new(clock),new Protection(),new Devices(),administrationAccess:access,administration:admin){ControllerContext=new(){HttpContext=context}};
    }
    private static void Access()
    {
        var a=new AccessRepo();var r=new AdminRepo();
        foreach(var (role,app) in new[]{("ADMIN","TURNNO"),("sysadmin","TURNNO"),("SysAdmin","OTHER")})
            Check(((ObjectResult)Controller(a,r,role,app).PendingDevices(new(),default).GetAwaiter().GetResult()).StatusCode==403,"Catalog bypass");
        Check(a.Calls==0&&r.Calls==0,"Forbidden request reached catalog");
        a.Allowed=false;Check(((ObjectResult)Controller(a,r).PendingDevices(new(),default).GetAwaiter().GetResult()).StatusCode==403&&r.Calls==0,"Stale role claim");
        a.Allowed=true;Check(((ObjectResult)Controller(a,r).PendingDevices(new(){PageSize=101},default).GetAwaiter().GetResult()).StatusCode==400,"Unbounded page");
        Check(((ObjectResult)Controller(a,r).PendingDevices(new(),default).GetAwaiter().GetResult()).StatusCode==200&&r.Calls==1,"Authorized pending");
    }
    private static void Approval()
    {
        var a=new AccessRepo();var r=new AdminRepo();
        foreach(var (outcome,http) in new[]{("AUTHORIZED",200),("ALREADY_AUTHORIZED",200),("REQUEST_NOT_FOUND",404),
            ("DEVICE_CHANGED",409),("REQUEST_SUPERSEDED",409),("DEVICE_DISABLED",409),("DEVICE_REVOKED",409),
            ("CONCURRENT_CHANGE",409),("RELINK_CONFIRMATION_REQUIRED",409),("INVALID_AUTHORIZATION_PAYLOAD",400),("unknown",503)})
        {
            r.Outcome=outcome;
            var response=(ObjectResult)Controller(a,r).AuthorizeDevice(Guid.NewGuid(),new("Synthetic","ENTRY",false),default).GetAwaiter().GetResult();
            Check(response.StatusCode==http&&r.Subject==Guid.Parse("00000000-0000-0000-0000-000000000012"),"Wrong authorization attribution/outcome");
        }
    }
}
