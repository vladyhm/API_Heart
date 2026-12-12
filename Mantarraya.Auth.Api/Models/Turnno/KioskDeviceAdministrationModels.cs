using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.Turnno;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record KioskDeviceAuthorizationRequest(string? DisplayName=null,string? DeviceAttendanceType=null,bool AllowDeviceKeyRelink=false);
public sealed class KioskPendingQuery
{
    public int PageNumber{get;set;}=1;
    public int PageSize{get;set;}=25;
    public string? RequestType{get;set;}
    public string? AndroidId{get;set;}
    public string? DeviceKeyId{get;set;}
    public long? ExistingKioskDeviceId{get;set;}
    public DateTimeOffset? CreatedFromUtc{get;set;}
    public DateTimeOffset? CreatedToUtc{get;set;}
    public DateTimeOffset? LastAttemptFromUtc{get;set;}
    public DateTimeOffset? LastAttemptToUtc{get;set;}
}
public sealed class KioskPendingData
{
    public Guid RequestId{get;set;}
    public string AndroidId{get;set;}="";
    public string DeviceKeyId{get;set;}="";
    public string KeyFingerprintSha256{get;set;}="";
    public string RequestType{get;set;}="";
    public string RequestStatus{get;set;}="";
    public DateTime CreatedAtUtc{get;set;}
    public DateTime LastAttemptAtUtc{get;set;}
    public long AttemptCount{get;set;}
    [JsonIgnore]public long? ExistingKioskDeviceId{get;set;}
    public bool CanAuthorize{get;set;}
    public string? Reason{get;set;}
}
public sealed record KioskPendingPage(object[] Items,int PageNumber,int PageSize,int TotalCount);
public sealed class KioskDeviceAdministrativeResult
{
    public string Outcome{get;set;}="";
    public Guid? RequestId{get;set;}
    public string? KioskDeviceId{get;set;}
    public DateTime? AuthorizedAtUtc{get;set;}
    public string? AppliedDisplayName{get;set;}
    public string? AppliedAttendanceType{get;set;}
}
