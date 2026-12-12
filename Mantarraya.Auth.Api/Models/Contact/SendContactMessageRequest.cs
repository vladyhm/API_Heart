namespace Mantarraya.Auth.Api.Models.Contact
{
    public sealed record SendContactMessageRequest(
        string FullName,
        string Email,
        string Phone,
        string Message);
}
