using System.Security.Claims;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Mantarraya.Auth.Api.Controllers.Turnno;

public sealed partial class KioskDevicesController
{
    private async Task<(Guid? Subject,ObjectResult? Error)> Administrator(CancellationToken ct)
    {
        if(!User.Identities.Any(i=>i.IsAuthenticated))return(null,Error(401,"USER_ACCESS","USER_UNAUTHENTICATED"));
        var subjects=User.FindAll(ClaimTypes.NameIdentifier).Concat(User.FindAll("sub")).Select(c=>c.Value).Distinct(StringComparer.Ordinal).ToArray();
        if(!RagTurnnoAccessPolicy.Allows(User)||!User.IsInRole("SysAdmin")||subjects.Length!=1||subjects[0].Length>200||!Guid.TryParse(subjects[0],out var subject))
            return(null,Error(403,"USER_ACCESS","USER_FORBIDDEN"));
        if(_administrationAccess is null||_administration is null)return(null,Error(503,"SERVICE","SERVICE_UNAVAILABLE"));
        return await _administrationAccess.CheckAsync(subject,ct)?(subject,null):(null,Error(403,"USER_ACCESS","USER_FORBIDDEN"));
    }

    [HttpGet("preregistrations")]
    [Authorize(Policy=RagTurnnoAccessPolicy.Name,Roles="SysAdmin")]
    public async Task<IActionResult> PendingDevices([FromQuery]KioskPendingQuery query,CancellationToken ct)
    {
        Response.Headers.CacheControl="no-store";
        try
        {
            var admin=await Administrator(ct);if(admin.Error is not null)return admin.Error;
            if(query.PageNumber<1||query.PageSize is <1 or >100||query.ExistingKioskDeviceId<=0||
                (query.RequestType is not null&&query.RequestType is not("NEW" or "UPDATE"))||
                (query.AndroidId is not null&&(query.AndroidId.Length!=16||!query.AndroidId.All(char.IsAsciiHexDigit)))||
                (query.DeviceKeyId is not null&&(query.DeviceKeyId.Length is <1 or >128||query.DeviceKeyId.Any(c=>c<33||c>126)))||
                query.CreatedFromUtc>=query.CreatedToUtc||query.LastAttemptFromUtc>=query.LastAttemptToUtc)
                return Error(400,"INPUT","INVALID_FILTERS");
            query.AndroidId=query.AndroidId?.ToLowerInvariant();
            return Ok(await _administration!.PendingAsync(query,ct));
        }
        catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}
        catch(Exception){return Error(503,"SERVICE","SERVICE_UNAVAILABLE");}
    }

    [HttpPost("preregistrations/{id:guid}/authorization")]
    [Authorize(Policy=RagTurnnoAccessPolicy.Name,Roles="SysAdmin")]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> AuthorizeDevice(Guid id,[FromBody]KioskDeviceAuthorizationRequest body,CancellationToken ct)
    {
        Response.Headers.CacheControl="no-store";
        try
        {
            var admin=await Administrator(ct);if(admin.Error is not null)return admin.Error;
            if(body.DisplayName is not null&&(body.DisplayName.Trim().Length is <1 or >120)||
                body.DeviceAttendanceType is not null&&body.DeviceAttendanceType is not("ENTRY" or "EXIT"))
                return Error(400,"INPUT","INVALID_AUTHORIZATION_PAYLOAD");
            var result=await _administration!.AuthorizeAsync(id,admin.Subject!.Value,body,ct);
            return result.Outcome switch{
                "AUTHORIZED" or "ALREADY_AUTHORIZED"=>Ok(result),"REQUEST_NOT_FOUND"=>Error(404,"CONFLICT",result.Outcome),
                "INVALID_AUTHORIZATION_PAYLOAD"=>Error(400,"INPUT",result.Outcome),
                "REQUEST_SUPERSEDED" or "DEVICE_CHANGED" or "IDENTITY_CONFLICT" or "DEVICE_DISABLED" or "DEVICE_REVOKED" or
                    "RELINK_CONFIRMATION_REQUIRED" or "AUTHORIZATION_PAYLOAD_CONFLICT" or "CONCURRENT_CHANGE"=>Error(409,"CONFLICT",result.Outcome),
                _=>Error(503,"SERVICE","SERVICE_UNAVAILABLE")};
        }
        catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}
        catch(Exception){return Error(503,"SERVICE","SERVICE_UNAVAILABLE");}
    }
}
