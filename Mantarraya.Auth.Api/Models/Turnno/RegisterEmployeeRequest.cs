using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.Turnno
{
    public sealed class RegisterEmployeeRequest
    {
        /// <summary>Teléfono opcional de diez dígitos ASCII. Duplicados no lo actualizan.</summary>
        [JsonPropertyName("telefono")]
        [JsonConverter(typeof(EmployeePhoneJsonConverter))]
        public string? Telefono { get; init; }

        [JsonPropertyName("nombre")]
        public string? Nombre { get; init; }

        [JsonPropertyName("primerApellido")]
        public string? PrimerApellido { get; init; }

        [JsonPropertyName("segundoApellido")]
        public string? SegundoApellido { get; init; }

        [JsonPropertyName("curp")]
        public string? Curp { get; init; }

        [JsonPropertyName("fechaNacimiento")]
        public string? FechaNacimiento { get; init; }
    }
}
