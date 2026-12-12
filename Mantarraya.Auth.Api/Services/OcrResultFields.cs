using Mantarraya.Auth.Api.Models.Turnno;

namespace Mantarraya.Auth.Api.Services;

internal static class OcrResultFields
{
    internal static readonly string[] Required = ["nombre", "primerApellido", "curp", "fechaNacimiento"];
    internal static Dictionary<string, string?> Values(OcrIneResponse r) => new()
    {
        ["nombre"] = r.Nombre, ["primerApellido"] = r.PrimerApellido, ["segundoApellido"] = r.SegundoApellido,
        ["curp"] = r.Curp, ["fechaNacimiento"] = r.FechaNacimiento, ["nombreCompleto"] = r.NombreCompleto,
        ["numeroLicencia"] = r.NumeroLicencia, ["tipoLicencia"] = r.TipoLicencia, ["autoridadEmisora"] = r.AutoridadEmisora,
        ["fechaExpedicion"] = r.FechaExpedicion, ["fechaVencimiento"] = r.FechaVencimiento
    };
    internal static OcrIneResponse Finish(OcrIneResponse r, Dictionary<string,string>? states = null, string? documentState = null)
    {
        var values = Values(r);
        states ??= new();
        foreach (var (field, value) in values) states.TryAdd(field, value is null ? "AUSENTE" : "LEIDO");
        r.EstadoCampos = states;
        r.CamposEncontrados = values.Where(x => x.Value is not null).Select(x => x.Key).ToArray();
        r.CamposFaltantes = Required.Where(x => values[x] is null).ToArray();
        r.RequiereRevision = r.CamposFaltantes.Count > 0 || states.Values.Any(x => x is "ILEGIBLE" or "AMBIGUO" or "INFERIDO") || documentState is "ILEGIBLE" or "NO_SOPORTADO";
        r.EstadoDocumento = documentState ?? (r.RequiereRevision ? "PARCIAL" : "PROCESADO");
        r.Mensaje = r.RequiereRevision ? "OCR requiere revisión. Completa y valida la identidad antes de registrar; no verifica autenticidad." : "OCR procesado. Revisa los datos antes de registrar; no verifica autenticidad.";
        return r;
    }
}
