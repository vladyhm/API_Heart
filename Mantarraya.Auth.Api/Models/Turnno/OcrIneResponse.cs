using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.Turnno
{
    public sealed class OcrIneResponse
    {
        [JsonPropertyName("tipoDocumento")]
        public string TipoDocumento { get; set; } = "INE";
        [JsonPropertyName("estadoDocumento")]
        public string EstadoDocumento { get; set; } = "PARCIAL";
        [JsonPropertyName("nombreCompleto")]
        public string? NombreCompleto { get; set; }
        [JsonPropertyName("numeroLicencia")]
        public string? NumeroLicencia { get; set; }
        [JsonPropertyName("tipoLicencia")]
        public string? TipoLicencia { get; set; }
        [JsonPropertyName("autoridadEmisora")]
        public string? AutoridadEmisora { get; set; }
        [JsonPropertyName("fechaExpedicion")]
        public string? FechaExpedicion { get; set; }
        [JsonPropertyName("fechaVencimiento")]
        public string? FechaVencimiento { get; set; }
        [JsonPropertyName("vigenciaTipo")]
        public string VigenciaTipo { get; set; } = "NO_DETERMINADA";
        [JsonPropertyName("estadoCampos")]
        public IReadOnlyDictionary<string, string> EstadoCampos { get; set; } = new Dictionary<string, string>();
        [JsonPropertyName("nombre")]
        public string? Nombre { get; set; }

        [JsonPropertyName("primerApellido")]
        public string? PrimerApellido { get; set; }

        [JsonPropertyName("segundoApellido")]
        public string? SegundoApellido { get; set; }

        [JsonPropertyName("curp")]
        public string? Curp { get; set; }

        [JsonPropertyName("fechaNacimiento")]
        public string? FechaNacimiento { get; set; }

        [JsonPropertyName("camposEncontrados")]
        public IReadOnlyList<string> CamposEncontrados { get; set; } = Array.Empty<string>();

        [JsonPropertyName("camposFaltantes")]
        public IReadOnlyList<string> CamposFaltantes { get; set; } = Array.Empty<string>();

        [JsonPropertyName("requiereRevision")]
        public bool RequiereRevision { get; set; }

        [JsonPropertyName("mensaje")]
        public string Mensaje { get; set; } = string.Empty;
    }
}
