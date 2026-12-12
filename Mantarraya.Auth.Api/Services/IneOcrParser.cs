using System.Globalization;
using System.Text.RegularExpressions;
using Mantarraya.Auth.Api.Models.Turnno;

namespace Mantarraya.Auth.Api.Services
{
    public sealed partial class IneOcrParser
    {
        public OcrIneResponse Parse(string ocrText)
        {
            var text = ocrText ?? string.Empty;
            var normalizedLines = text
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(line => Regex.Replace(line, @"\s+", " ").Trim())
                .Where(line => line.Length > 0)
                .ToArray();

            var curp = ExtractCurp(text);
            var birthDate = ExtractBirthDate(text, curp);
            var (firstLastName, secondLastName, name) = ExtractNameParts(normalizedLines);

            var response = BuildResponse(name, firstLastName, secondLastName, curp, birthDate);
            var dateRead = BirthDateRegex().Match(text);
            var inferred = birthDate is not null && !(dateRead.Success && TryNormalizeDate(dateRead.Groups["date"].Value, out _));
            var states = new Dictionary<string, string>();
            if (inferred) states["fechaNacimiento"] = "INFERIDO";
            else if (birthDate is null && text.Contains("NACIMIENTO", StringComparison.OrdinalIgnoreCase)) states["fechaNacimiento"] = "ILEGIBLE";
            if (curp is null && text.Contains("CURP", StringComparison.OrdinalIgnoreCase)) states["curp"] = "ILEGIBLE";
            if (name is null && normalizedLines.Any(ContainsNameLabel)) states["nombre"] = "ILEGIBLE";
            if (firstLastName is null && normalizedLines.Any(ContainsNameLabel)) states["primerApellido"] = "ILEGIBLE";
            return OcrResultFields.Finish(response, states,
                string.IsNullOrWhiteSpace(text) ? "ILEGIBLE" : null);
        }

        internal static OcrIneResponse BuildResponse(string? name, string? firstLastName, string? secondLastName, string? curp, string? birthDate)
        {
            var found = new List<string>();
            var missing = new List<string>();

            AddFieldStatus("nombre", name, found, missing);
            AddFieldStatus("primerApellido", firstLastName, found, missing);
            AddFieldStatus("curp", curp, found, missing);
            AddFieldStatus("fechaNacimiento", birthDate, found, missing);

            if (!string.IsNullOrWhiteSpace(secondLastName))
            {
                found.Add("segundoApellido");
            }

            var requiresReview = missing.Count > 0;

            return OcrResultFields.Finish(new OcrIneResponse
            {
                Nombre = name,
                PrimerApellido = firstLastName,
                SegundoApellido = secondLastName,
                Curp = curp,
                FechaNacimiento = birthDate,
                CamposEncontrados = found,
                CamposFaltantes = missing,
                RequiereRevision = requiresReview,
                Mensaje = requiresReview
                    ? "OCR parcial. Revisa y completa los datos antes de registrar."
                    : "OCR procesado. Revisa los datos antes de registrar."
            });
        }

        private static void AddFieldStatus(string fieldName, string? value, List<string> found, List<string> missing)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                missing.Add(fieldName);
                return;
            }

            found.Add(fieldName);
        }

        private static string? ExtractCurp(string text)
        {
            var match = CurpRegex().Match(text.ToUpperInvariant());
            if (match.Success) return match.Value;

            var spacedMatch = SpacedCurpRegex().Match(text.ToUpperInvariant());
            return spacedMatch.Success ? Regex.Replace(spacedMatch.Value, @"\s", string.Empty) : null;
        }

        private static string? ExtractBirthDate(string text, string? curp)
        {
            var labeledDate = BirthDateRegex().Match(text);
            if (labeledDate.Success && TryNormalizeDate(labeledDate.Groups["date"].Value, out var normalized))
            {
                return normalized;
            }

            if (!string.IsNullOrWhiteSpace(curp) && curp.Length >= 10)
            {
                var yy = curp.Substring(4, 2);
                var mm = curp.Substring(6, 2);
                var dd = curp.Substring(8, 2);
                var currentYear = DateTime.UtcNow.Year % 100;
                var century = int.Parse(yy, CultureInfo.InvariantCulture) <= currentYear ? 2000 : 1900;

                if (DateOnly.TryParseExact(
                    $"{century + int.Parse(yy, CultureInfo.InvariantCulture):0000}-{mm}-{dd}",
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var date))
                {
                    return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                }
            }

            return null;
        }

        private static bool TryNormalizeDate(string rawDate, out string normalized)
        {
            var formats = new[] { "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "dd.MM.yyyy", "d.M.yyyy", "yyyy-MM-dd" };
            if (DateOnly.TryParseExact(
                rawDate.Trim(),
                formats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date))
            {
                normalized = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                return true;
            }

            normalized = string.Empty;
            return false;
        }

        private static (string? FirstLastName, string? SecondLastName, string? Name) ExtractNameParts(IReadOnlyList<string> lines)
        {
            var nameLabelIndex = Array.FindIndex(lines.ToArray(), line =>
                IsNameLabel(line) || ContainsNameLabel(line));

            if (nameLabelIndex < 0)
            {
                return (null, null, null);
            }

            var firstLineValue = RemoveNameLabel(lines[nameLabelIndex]);
            var candidates = new[] { firstLineValue }
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Concat(lines.Skip(nameLabelIndex + 1)
                    .TakeWhile(line => !IsNameBoundary(line))
                    .Select(RemoveTextAfterNameBoundary)
                    .Where(IsNameCandidate))
                .Take(4)
                .ToArray();

            if (candidates.Length < 2)
            {
                return (null, null, null);
            }

            var firstLastName = candidates[0];
            var secondLastName = candidates.Length >= 3 ? candidates[1] : null;
            var givenNames = candidates.Length >= 3
                ? string.Join(" ", candidates.Skip(2))
                : candidates[1];

            return (firstLastName, secondLastName, givenNames);
        }

        private static bool IsNameLabel(string line)
        {
            var normalized = RemoveDiacritics(line).ToUpperInvariant();
            return Regex.IsMatch(normalized, @"^NOMBRE(?:\s*\(S\)|S)?$");
        }

        private static bool ContainsNameLabel(string line)
        {
            var normalized = RemoveDiacritics(line).ToUpperInvariant();
            return Regex.IsMatch(normalized, @"\bNOMBRE(?:\s*\(S\)|S)?\b");
        }

        private static string RemoveNameLabel(string line)
        {
            return Regex.Replace(line, @"^\s*NOMBRE(?:\s*\(S\)|S)?\s*", string.Empty, RegexOptions.IgnoreCase).Trim();
        }

        private static bool IsNameBoundary(string line)
        {
            var normalized = RemoveDiacritics(line).ToUpperInvariant();
            return new[]
            {
                "DOMICILIO",
                "SEXO",
                "CLAVE DE ELECTOR",
                "CURP",
                "FECHA DE NACIMIENTO",
                "ANO DE REGISTRO",
                "SECCION",
                "VIGENCIA"
            }.Any(boundary => normalized.StartsWith(boundary, StringComparison.Ordinal));
        }

        private static string RemoveTextAfterNameBoundary(string line)
        {
            var normalized = RemoveDiacritics(line).ToUpperInvariant();
            var boundaryIndex = new[]
            {
                "DOMICILIO",
                "SEXO",
                "CLAVE DE ELECTOR",
                "CURP",
                "FECHA DE NACIMIENTO",
                "ANO DE REGISTRO",
                "SECCION",
                "VIGENCIA"
            }
            .Select(boundary => normalized.IndexOf(boundary, StringComparison.Ordinal))
            .Where(index => index >= 0)
            .DefaultIfEmpty(normalized.Length)
            .Min();

            return line[..Math.Min(boundaryIndex, line.Length)].Trim();
        }

        private static string RemoveDiacritics(string value)
        {
            return string.Concat(value.Normalize(System.Text.NormalizationForm.FormD)
                .Where(character => CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark));
        }

        private static bool IsNameCandidate(string line)
        {
            if (line.Length < 2)
            {
                return false;
            }

            var upper = line.ToUpperInvariant();
            var label = RemoveDiacritics(upper);
            var blockedPrefixes = new[]
            {
                "NOMBRE",
                "ANO DE REGISTRO",
                "DOMICILIO",
                "CLAVE",
                "CURP",
                "FECHA",
                "SEXO",
                "ESTADO",
                "MUNICIPIO",
                "SECCION",
                "LOCALIDAD",
                "EMISION",
                "VIGENCIA"
            };

            return !blockedPrefixes.Any(prefix => label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) &&
                   Regex.IsMatch(upper, @"^[A-ZÁÉÍÓÚÜÑ ]+$");
        }

        [GeneratedRegex(@"[A-Z]{4}[0-9]{6}[HM][A-Z]{5}[A-Z0-9]{2}", RegexOptions.Compiled)]
        private static partial Regex CurpRegex();

        [GeneratedRegex(@"(?<![A-Z0-9])[A-Z](?:\s*[A-Z]){3}(?:\s*[0-9]){6}\s*[HM](?:\s*[A-Z]){5}(?:\s*[A-Z0-9]){2}(?![A-Z0-9])", RegexOptions.Compiled)]
        private static partial Regex SpacedCurpRegex();

        [GeneratedRegex(@"(?:FECHA\s+DE\s+NACIMIENTO|NACIMIENTO)\s*:?\s*(?:SECCI[OÓ]N\s*)?(?<date>\d{1,2}[./-]\d{1,2}[./-]\d{4}|\d{4}-\d{2}-\d{2})", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
        private static partial Regex BirthDateRegex();
    }
}
