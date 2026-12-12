namespace Mantarraya.Auth.Api.Models.Turnno;

public sealed class KioskNotificationWork
{
    public string Kind{get;set;}="";
    public Guid EventId{get;set;}
    public Guid RequestId{get;set;}
    public string RequestType{get;set;}="";
    public Guid LeaseId{get;set;}
    public DateTime LeaseUntilUtc{get;set;}
    public DateTime DeadlineUtc{get;set;}
    public byte[]? TokenDigest{get;set;}
    public Guid? UserId{get;set;}
    public int? DeviceRegistrationId{get;set;}
}
// Token existe solo en la lectura en memoria de Auth. Nunca se serializa a outbox/evidencia/HTTP.
public sealed class KioskNotificationRecipient
{
    public Guid UserId{get;set;}
    public int DeviceRegistrationId{get;set;}
    public string PushToken{get;set;}="";
    public byte[] Digest=>System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(PushToken));
}
