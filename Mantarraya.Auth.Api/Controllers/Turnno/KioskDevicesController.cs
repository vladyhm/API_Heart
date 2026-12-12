using System.Globalization;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Mantarraya.Auth.Api.Controllers.Turnno;

[ApiController]
[Route("api/turnno/kiosk-devices")]
[ApiExplorerSettings(GroupName = "RAG-TURNNO")]
public sealed partial class KioskDevicesController(KioskDeviceProofValidator proofValidator,
    IKioskDeviceProtectionRepository protection, IKioskDeviceAuthorizationRepository devices,
    IKioskDeviceRegistrationRepository? registrations = null,IKioskAdministrationAccess? administrationAccess=null,
    IKioskDeviceAdministrationRepository? administration=null) : ControllerBase
{
    private readonly IKioskDeviceRegistrationRepository? _registrations = registrations;
    private readonly IKioskAdministrationAccess? _administrationAccess=administrationAccess;
    private readonly IKioskDeviceAdministrationRepository? _administration=administration;
    [HttpPost("validation")]
    [Authorize(Policy = RagTurnnoAccessPolicy.Name)]
    public async Task<IActionResult> ValidateDevice(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (!User.Identities.Any(identity => identity.IsAuthenticated)) return Error(401, "USER_ACCESS", "USER_UNAUTHENTICATED");
        if (!RagTurnnoAccessPolicy.Allows(User)) return Error(403, "USER_ACCESS", "USER_FORBIDDEN");
        try
        {
            var body = await KioskDeviceRequestBody.ReadAsync(Request, cancellationToken);
            if (body is null) return Error(413, "INPUT", "BODY_TOO_LARGE");
            var proof = proofValidator.Validate(Request, body);
            if (!proof.Success) return Error(403, "DEVICE", proof.Reason);
            var identity = proof.Identity!;
            var protectedRequest = await protection.ProtectAsync(identity.KeyFingerprint, proof.NonceHash!,
                proof.SignedAtUtc, "VALIDATE", cancellationToken);
            switch (protectedRequest.Outcome)
            {
                case "REPLAY": return Error(403, "DEVICE", "DEVICE_NONCE_REPLAYED");
                case "EXPIRED": return Error(403, "DEVICE", "DEVICE_PROOF_EXPIRED");
                case "THROTTLED":
                    var retry = Math.Clamp(protectedRequest.RetryAfterSeconds ?? 60, 1, 60);
                    Response.Headers.RetryAfter = retry.ToString(CultureInfo.InvariantCulture);
                    return StatusCode(429, new KioskDeviceApiError("SERVICE", "THROTTLED", retry));
                case "ACCEPTED": break;
                default: return Error(503, "SERVICE", "SERVICE_UNAVAILABLE");
            }
            var state = await devices.GetStateAsync(identity.AndroidId, identity.DeviceKeyId, identity.KeyFingerprint, cancellationToken);
            var identityMatches = state is not null && state.AndroidId == identity.AndroidId &&
                state.DeviceKeyId == identity.DeviceKeyId && state.KeyFingerprint == identity.KeyFingerprint &&
                state.PublicKey is not null && state.PublicKey.AsSpan().SequenceEqual(identity.PublicKey);
            if (state?.KioskDeviceId is > 0)
            {
                if (!identityMatches) return Error(503, "SERVICE", "SERVICE_UNAVAILABLE");
                if (state!.Status == "ACTIVE") return Ok(new KioskDeviceValidationResponse("AUTHORIZED", state.KioskDeviceId!.Value.ToString(CultureInfo.InvariantCulture)));
                if (state!.Status == "DISABLED") return Error(403, "DEVICE", "DEVICE_DISABLED");
                if (state!.Status == "REVOKED") return Error(403, "DEVICE", "DEVICE_REVOKED");
                return Error(503, "SERVICE", "SERVICE_UNAVAILABLE");
            }
            if (state?.CandidateStatus is not null && !identityMatches)
                return Error(503, "SERVICE", "SERVICE_UNAVAILABLE");
            var reason = state?.CandidateStatus switch
            {
                "PENDING" => "DEVICE_PENDING", "SUPERSEDED" => "REQUEST_SUPERSEDED", "AUTHORIZED" => "REQUEST_NOT_CURRENT",
                null => "DEVICE_NOT_FOUND", _ => "SERVICE_UNAVAILABLE"
            };
            return Error(reason == "SERVICE_UNAVAILABLE" ? 503 : 403, reason == "SERVICE_UNAVAILABLE" ? "SERVICE" : "DEVICE", reason);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { return Error(503, "SERVICE", "SERVICE_UNAVAILABLE"); }
    }

    private ObjectResult Error(int status, string category, string reason) => StatusCode(status, new KioskDeviceApiError(category, reason));
}
