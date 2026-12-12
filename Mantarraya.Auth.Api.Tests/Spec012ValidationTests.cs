using Mantarraya.Auth.Api.Controllers.Turnno;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using static Spec012TestFixtures;

internal static class Spec012ValidationTests
{
    internal static IEnumerable<(string Name, Action Test)> All =>
    [
        ("Spec012 validador solo autoriza ACTIVE exacto y serializa bigint seguro", Active),
        ("Spec012 validador distingue pendiente histórica y estados restringidos", States),
        ("Spec012 fallo de proof o usuario no consume nonce ni consulta estado", DeniedBeforeStorage),
        ("Spec012 replay compartido sobrevive recreación del controlador con doble", Replay),
        ("Spec012 fallo de protección o lectura se sanitiza y falla cerrado", FailClosed)
    ];
    private static ObjectResult Call(Identity id, Clock clock, Protection protection, Devices devices, DefaultHttpContext? context = null)
    {
        var controller = new KioskDevicesController(new KioskDeviceProofValidator(clock), protection, devices)
        { ControllerContext = new ControllerContext { HttpContext = context ?? id.Context(clock) } };
        var result = (ObjectResult)controller.ValidateDevice(CancellationToken.None).GetAwaiter().GetResult();
        Check(controller.Response.Headers.CacheControl == "no-store", "Falta no-store.");
        return result;
    }
    private static KioskDeviceAuthorizationState State(Identity id, string status = "ACTIVE", string? candidate = null) => new()
    {
        KioskDeviceId = 9007199254740993, AndroidId = id.AndroidId, DeviceKeyId = id.KeyId,
        PublicKey = id.PublicKey, KeyFingerprint = id.Fingerprint, Status = status, CandidateStatus = candidate
    };
    private static void Active()
    {
        using var id = new Identity(); var clock = new Clock(); var protection = new Protection(); var devices = new Devices { State = State(id) };
        var result = Call(id, clock, protection, devices);
        Check(result.StatusCode == 200 && result.Value is KioskDeviceValidationResponse { Outcome: "AUTHORIZED", KioskDeviceId: "9007199254740993" }, "No autoriza exacto.");
        devices.State!.PublicKey = new byte[65];
        Check(Call(id, clock, protection, devices).StatusCode != 200, "Huella sin bytes autorizó.");
    }
    private static void States()
    {
        using var id = new Identity(); var clock = new Clock();
        foreach (var (status, candidate, reason) in new[] {
            ("DISABLED", (string?)null, "DEVICE_DISABLED"), ("REVOKED", null, "DEVICE_REVOKED"),
            ("", "PENDING", "DEVICE_PENDING"), ("", "SUPERSEDED", "REQUEST_SUPERSEDED"),
            ("", "AUTHORIZED", "REQUEST_NOT_CURRENT"), ("", null, "DEVICE_NOT_FOUND") })
        {
            var state = State(id, status, candidate);
            if (status == "") state.KioskDeviceId = null;
            var result = Call(id, clock, new Protection(), new Devices { State = state });
            Check(result.StatusCode == 403 && result.Value is KioskDeviceApiError error && error.Reason == reason, "Estado incorrecto.");
        }
        var inconsistent = State(id, "", "PENDING"); inconsistent.KioskDeviceId = null; inconsistent.PublicKey = new byte[65];
        Check(Call(id, clock, new Protection(), new Devices { State = inconsistent }).StatusCode == 503, "Candidata sin mismos bytes se consideró conocida.");
    }
    private static void DeniedBeforeStorage()
    {
        using var id = new Identity(); var clock = new Clock(); var protection = new Protection(); var devices = new Devices();
        var context = id.Context(clock); context.User = Member("OTHER");
        Check(Call(id, clock, protection, devices, context).StatusCode == 403, "Ámbito ajeno aceptado.");
        context = id.Context(clock); context.User = new();
        Check(Call(id, clock, protection, devices, context).StatusCode == 401, "Anónimo aceptado.");
        context = id.Context(clock); context.Request.Headers.Remove(TurnnoDeviceRequestSignatureValidator.SignatureHeader);
        Check(Call(id, clock, protection, devices, context).StatusCode == 403, "Firma ausente aceptada.");
        Check(protection.Calls == 0 && devices.Calls == 0, "Efectos antes de prueba/usuario.");
    }
    private static void Replay()
    {
        using var id = new Identity(); var clock = new Clock(); var protection = new Protection(); var devices = new Devices { State = State(id) };
        var nonce = Guid.NewGuid().ToString("D");
        Check(Call(id, clock, protection, devices, id.Context(clock, nonce: nonce)).StatusCode == 200, "Inicial rechazada.");
        var result = Call(id, clock, protection, devices, id.Context(clock, nonce: nonce));
        Check(result.Value is KioskDeviceApiError { Reason: "DEVICE_NONCE_REPLAYED" } && devices.Calls == 1, "Replay hizo negocio.");
    }
    private static void FailClosed()
    {
        using var id = new Identity(); var clock = new Clock(); var protection = new Protection { Throw = true }; var devices = new Devices();
        Check(Call(id, clock, protection, devices).StatusCode == 503 && devices.Calls == 0, "DB caída permitió negocio.");
        protection.Throw = false; protection.Outcome = "THROTTLED";
        Check(Call(id, clock, protection, devices).StatusCode == 429 && devices.Calls == 0, "Cuota no aplicada.");
        protection.Outcome = "ACCEPTED"; devices.Throw = true;
        var result = Call(id, clock, protection, devices);
        Check(result.StatusCode == 503 && result.Value is KioskDeviceApiError { Reason: "SERVICE_UNAVAILABLE" }, "Fallo interno expuesto.");
    }
}
