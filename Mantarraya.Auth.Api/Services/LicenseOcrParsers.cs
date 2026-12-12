using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Mantarraya.Auth.Api.Models.Turnno;

namespace Mantarraya.Auth.Api.Services;

public static class LicenseOcrParsers
{
    public const string Michoacan = "LICENCIA_MICHOACAN_REFERENCIA";
    public const string Guerrero = "LICENCIA_GUERRERO_LA_UNION_REFERENCIA";
    public static bool IsSupportedSelector(string? type) => type is null or "INE" or Michoacan or Guerrero;

    public static OcrIneResponse Parse(string text, string type)
    {
        var r = new OcrIneResponse { TipoDocumento = type };
        if (string.IsNullOrWhiteSpace(text)) return OcrResultFields.Finish(r, documentState: "ILEGIBLE");
        var rawLines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(x => Regex.Replace(x.ToUpperInvariant(), @"\s+", " "))
            .Where(x => !Regex.IsMatch(x, @"^[0-9]{1,2}$")).ToArray();
        var lines = rawLines.Select(Normalize).ToArray();
        var joined = string.Join("\n", lines);
        var mich = type == Michoacan && joined.Contains("MICHOACAN") && joined.Contains("SECRETARIA DE SEGURIDAD PUBLICA") && joined.Contains("LICENCIA PARA CONDUCIR") && joined.Contains("APELLIDO PATERNO");
        var guer = type == Guerrero && joined.Contains("GUERRERO") && joined.Contains("LA UNION DE ISIDORO MONTES DE OCA") && lines.Any(IsGuerreroTitle);
        if (!mich && !guer) return OcrResultFields.Finish(r, documentState: "NO_SOPORTADO");
        var states = new Dictionary<string,string>();
        var labels = new[] { "CURP", "APELLIDO PATERNO", "APELLIDO MATERNO", "NOMBRE", "FECHA DE NACIMIENTO", "FECHA DE EXPEDICION", "FECHA DE VENCIMIENTO", "TIPO DE LICENCIA", "NUMERO DE LICENCIA", "EXPEDICION", "VENCIMIENTO" };
        string? Read(string label, string field, Func<string,string?> parse)
        {
            var candidates = new List<string>();
            var present = false;
            for (var i = 0; i < lines.Length; i++)
            {
                var line = Regex.Replace(lines[i], @"^\d+\s+(?=CURP|APELLIDO|NOMBRE|FECHA|TIPO|NUMERO)", "");
                if (!line.StartsWith(label, StringComparison.Ordinal)) continue;
                if (line.Length > label.Length && char.IsLetter(line[label.Length]) && !line[label.Length..].StartsWith("(S)")) continue;
                present = true;
                var rawLine = Regex.Replace(rawLines[i], @"^\d+\s+(?=CURP|APELLIDO|NOMBRE|FECHA|TIPO|N[UÚ]MERO)", "");
                var inline = Regex.Replace(rawLine[label.Length..], @"^\(S\)", "").Trim(' ', ':', '|');
                if (inline.Length > 0) candidates.Add(inline);
                for (var j = i + 1; j < lines.Length; j++)
                {
                    var next = Regex.Replace(lines[j], @"^\d+\s+(?=CURP|APELLIDO|NOMBRE|FECHA|TIPO|NUMERO)", "");
                    if (labels.Any(x => next.StartsWith(x, StringComparison.Ordinal)) || next is "AUTOMOVILISTA" or "CHOFER" || next.StartsWith("LIC.")) break;
                    candidates.Add(rawLines[j]);
                    // Date values may span competing lines. Text fields use their explicitly labeled line only.
                    if (!field.StartsWith("fecha", StringComparison.Ordinal)) break;
                }
            }
            if (candidates.Contains("[AMBIGUO]")) { states[field] = "AMBIGUO"; return null; }
            var parsed = candidates.Select(parse).Where(x => x is not null).Distinct().ToArray();
            states[field] = !present ? "AUSENTE" : parsed.Length == 0 ? "ILEGIBLE" : parsed.Length > 1 ? "AMBIGUO" : "LEIDO";
            return parsed.Length == 1 ? parsed[0] : null;
        }
        static string? Name(string value) => Regex.IsMatch(value, @"^[A-ZÁÉÍÓÚÜÑ ]{2,}$") ? value : null;
        if (mich)
        {
            r.Nombre = Read("NOMBRE", "nombre", Name);
            r.PrimerApellido = Read("APELLIDO PATERNO", "primerApellido", Name);
            r.SegundoApellido = Read("APELLIDO MATERNO", "segundoApellido", Name);
            r.Curp = Read("CURP", "curp", x => Regex.IsMatch(x, @"^[A-Z]{4}[0-9]{6}[HM][A-Z]{5}[A-Z0-9]{2}$") ? x : null);
            r.FechaNacimiento = Read("FECHA DE NACIMIENTO", "fechaNacimiento", Date);
            r.FechaExpedicion = Read("FECHA DE EXPEDICION", "fechaExpedicion", Date);
            r.FechaVencimiento = Read("FECHA DE VENCIMIENTO", "fechaVencimiento", Date);
            r.NumeroLicencia = Read("NUMERO DE LICENCIA", "numeroLicencia", x => Regex.IsMatch(x, @"^[A-Z0-9-]+$") ? x : null);
            r.TipoLicencia = Read("TIPO DE LICENCIA", "tipoLicencia", x => Regex.IsMatch(x, @"^[A-Z]$") ? x : null);
            r.AutoridadEmisora = "SECRETARIA DE SEGURIDAD PUBLICA";
            if (lines.Any(x => x == "PERMANENTE" || x.StartsWith("FECHA DE VENCIMIENTO") && x.Contains("PERMANENTE")))
            {
                var contradiction = r.FechaVencimiento is not null || states["fechaVencimiento"] == "AMBIGUO";
                r.FechaVencimiento = null;
                r.VigenciaTipo = "PERMANENTE";
                states["fechaVencimiento"] = contradiction ? "AMBIGUO" : "AUSENTE";
                states["vigenciaTipo"] = contradiction ? "AMBIGUO" : "LEIDO";
            }
        }
        else
        {
            var title = Array.FindIndex(lines, IsGuerreroTitle);
            var nameLines = rawLines.Skip(title + 1).TakeWhile(x => !Normalize(x).StartsWith("EXPEDICION")).ToArray();
            r.NombreCompleto = nameLines.Length > 0 && nameLines.All(x => Name(x) is not null) ? string.Join(" ", nameLines) : null;
            states["nombreCompleto"] = r.NombreCompleto is null ? "ILEGIBLE" : "LEIDO";
            r.FechaExpedicion = Read("EXPEDICION", "fechaExpedicion", Date);
            r.FechaVencimiento = Read("VENCIMIENTO", "fechaVencimiento", Date);
            var numbers = lines.Where(x => Regex.IsMatch(x, @"^[A-Z]+-[0-9]+$")).Distinct().ToArray();
            r.NumeroLicencia = numbers.Length == 1 ? numbers[0] : null;
            states["numeroLicencia"] = numbers.Length > 1 ? "AMBIGUO" : numbers.Length == 0 ? "ILEGIBLE" : "LEIDO";
            var types = lines.Where(x => x is "CHOFER" or "AUTOMOVILISTA" or "MOTOCICLISTA").Distinct().ToArray();
            r.TipoLicencia = types.Length == 1 ? types[0] : null;
            states["tipoLicencia"] = types.Length > 1 ? "AMBIGUO" : types.Length == 0 ? "ILEGIBLE" : "LEIDO";
            r.AutoridadEmisora = "LA UNION DE ISIDORO MONTES DE OCA";
        }
        if (r.FechaVencimiento is not null) r.VigenciaTipo = "FECHA";
        states.TryAdd("vigenciaTipo", r.VigenciaTipo == "NO_DETERMINADA" ? "AUSENTE" : "LEIDO");
        return OcrResultFields.Finish(r, states);
    }

    private static string Normalize(string value) => string.Concat(value.ToUpperInvariant().Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).Normalize(NormalizationForm.FormC);
    private static bool IsGuerreroTitle(string text) => text is "LICENCIA DE CONDUCIR" or "LICENCIA DE CONDUC";
    private static string? Date(string text)
    {
        var raw = Regex.Replace(Normalize(text), @"\s*\|\s*", " ").Trim();
        var months = new[] { "ENE", "FEB", "MAR", "ABR", "MAY", "JUN", "JUL", "AGO", "SEP", "OCT", "NOV", "DIC" };
        for (var i = 0; i < months.Length; i++) raw = Regex.Replace(raw, $@"\b{months[i]}\b", (i + 1).ToString("00", CultureInfo.InvariantCulture));
        return DateOnly.TryParseExact(raw, ["dd MM yyyy", "d MM yyyy", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
    }
}
