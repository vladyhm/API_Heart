using System.Globalization;
using Mantarraya.Auth.Api.Models.Turnno;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Mantarraya.Auth.Api.Controllers.Turnno;

public sealed partial class KioskDevicesController
{
    [HttpPost("preregistrations")]
    [AllowAnonymous]
    public async Task<IActionResult> PreRegisterDevice(CancellationToken ct)
    {
        Response.Headers.CacheControl="no-store";
        try
        {
            var body=await Services.KioskDeviceRequestBody.ReadAsync(Request,ct);
            if(body is null) return Error(413,"INPUT","BODY_TOO_LARGE");
            var proof=proofValidator.Validate(Request,body);
            if(!proof.Success) return Error(403,"DEVICE",proof.Reason);
            var protectionResult=await protection.ProtectAsync(proof.Identity!.KeyFingerprint,proof.NonceHash!,proof.SignedAtUtc,"PREREGISTER",ct);
            switch(protectionResult.Outcome)
            {
                case "REPLAY": return Error(403,"DEVICE","DEVICE_NONCE_REPLAYED");
                case "EXPIRED": return Error(403,"DEVICE","DEVICE_PROOF_EXPIRED");
                case "THROTTLED":
                    var seconds=Math.Clamp(protectionResult.RetryAfterSeconds??60,1,60);
                    Response.Headers.RetryAfter=seconds.ToString(CultureInfo.InvariantCulture);
                    return StatusCode(429,new KioskDeviceApiError("SERVICE","THROTTLED",seconds));
                case "ACCEPTED": break;
                default: return Error(503,"SERVICE","SERVICE_UNAVAILABLE");
            }
            if(_registrations is null) return Error(503,"SERVICE","SERVICE_UNAVAILABLE");
            var result=await _registrations.PreRegisterAsync(proof.Identity!,ct);
            return result.Outcome switch
            {
                "PENDING_CREATED" => StatusCode(201,result),
                "ALREADY_PENDING" or "ALREADY_AUTHORIZED" or "REQUEST_SUPERSEDED" => Ok(result),
                "REQUEST_NOT_CURRENT" or "IDENTITY_CONFLICT" or "CONCURRENT_CHANGE" => Error(409,"CONFLICT",result.Outcome),
                _ => Error(503,"SERVICE","SERVICE_UNAVAILABLE")
            };
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception){return Error(503,"SERVICE","SERVICE_UNAVAILABLE");}
    }
}
