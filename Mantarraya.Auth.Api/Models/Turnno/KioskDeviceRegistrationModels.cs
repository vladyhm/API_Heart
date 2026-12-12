namespace Mantarraya.Auth.Api.Models.Turnno;

public sealed class KioskDevicePreRegistrationResult
{
    public string Outcome { get; set; } = "";
    public Guid? RequestId { get; set; }
    public string? RequestType { get; set; }
    public string? RequestStatus { get; set; }
    public Guid? SupersededByRequestId { get; set; }
}
