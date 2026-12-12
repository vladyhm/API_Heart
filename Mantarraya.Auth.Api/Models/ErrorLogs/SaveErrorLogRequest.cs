using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.ErrorLogs
{
    public sealed class SaveErrorLogRequest
    {
        public string? Screen { get; init; }
        public string? Button { get; init; }
        public string? CustomError { get; init; }
        public string? Error { get; init; }
        public string? UserEmail { get; init; }

        [JsonPropertyName("usuario/correoelectronico")]
        public string? UsuarioCorreoElectronico { get; init; }

        public string? ResolveUserIdentifier()
        {
            if (!string.IsNullOrWhiteSpace(UserEmail))
            {
                return UserEmail;
            }

            if (!string.IsNullOrWhiteSpace(UsuarioCorreoElectronico))
            {
                return UsuarioCorreoElectronico;
            }

            return null;
        }
    }
}
