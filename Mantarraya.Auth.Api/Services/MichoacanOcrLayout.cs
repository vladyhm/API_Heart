using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Mantarraya.Auth.Api.Services;

// Solo el formato aprobado: relacionar etiquetas/valores por posición, no por orden de columnas.
internal static class MichoacanOcrLayout
{
    private static readonly string[] Labels = ["CURP", "APELLIDO PATERNO", "APELLIDO MATERNO", "NOMBRE(S)", "FECHA DE NACIMIENTO", "FECHA DE EXPEDICION", "FECHA DE VENCIMIENTO", "TIPO DE LICENCIA", "NUMERO DE LICENCIA"];
    private sealed record Line(string Text, string Normalized, double Left, double Top, double Right, double Bottom);
    internal static bool TryOrder(JsonElement source, out List<string> ordered)
    {
        ordered = new();
        var lines = new List<Line>();
        foreach (var item in source.EnumerateArray())
        {
            if (!item.TryGetProperty("content", out var content) || !item.TryGetProperty("polygon", out var polygon)) return false;
            var coords = polygon.EnumerateArray().Select(x => x.GetDouble()).ToArray();
            if (coords.Length != 8) return false;
            var text = content.GetString() ?? "";
            var normalized = string.Concat(text.ToUpperInvariant().Normalize(NormalizationForm.FormD)
                .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
            normalized = Regex.Replace(normalized, @"\s+", " ").Trim();
            lines.Add(new(text, normalized, coords.Where((_, i) => i % 2 == 0).Min(), coords.Where((_, i) => i % 2 != 0).Min(),
                coords.Where((_, i) => i % 2 == 0).Max(), coords.Where((_, i) => i % 2 != 0).Max()));
        }
        if (!lines.Any(x => x.Normalized.Contains("MICHOACAN")) || !lines.Any(x => x.Normalized == "SECRETARIA DE SEGURIDAD PUBLICA")
            || !lines.Any(x => x.Normalized == "LICENCIA PARA CONDUCIR")) return false;
        bool IsLabel(Line line) => Labels.Contains(line.Normalized);
        var pairs = new Dictionary<Line, Line>();
        var ambiguous = new HashSet<Line>();
        foreach (var label in lines.Where(IsLabel))
        {
            var height = Math.Max(1, label.Bottom - label.Top);
            var candidates = lines.Where(x => !IsLabel(x) && !Regex.IsMatch(x.Normalized, @"^\d+$")
                && x.Top >= label.Top + height * .65 && x.Top <= label.Bottom + height * 3
                && x.Left >= label.Left - height && x.Left <= label.Right + (label.Right - label.Left) * .5)
                .OrderBy(x => x.Top).ToArray();
            if (candidates.Length == 0) continue;
            var closest = candidates[0];
            if (candidates.Skip(1).Any(x => Math.Abs(x.Top - closest.Top) < height * .5) || pairs.Values.Contains(closest))
            {
                ambiguous.Add(label);
                continue;
            }
            pairs[label] = closest;
        }
        var values = pairs.Values.ToHashSet();
        foreach (var line in lines)
        {
            if (values.Contains(line)) continue;
            ordered.Add(line.Text);
            if (ambiguous.Contains(line)) ordered.Add("[AMBIGUO]");
            if (pairs.TryGetValue(line, out var value)) ordered.Add(value.Text);
        }
        return true;
    }
}
