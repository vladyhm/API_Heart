using System.Globalization;
using Mantarraya.Auth.Api.Models.Turnno;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Processing;

namespace Mantarraya.Auth.Api.Services;

// Coordinates a bounded second reading of the same document, without guessing CURP characters.
public sealed class IneOcrService(
    DocumentIntelligenceService documentIntelligence,
    IneOcrParser parser,
    ILogger<IneOcrService> logger,
    TimeProvider? timeProvider = null)
{
    public async Task<OcrIneResponse> AnalyzeAsync(Stream image, string contentType, CancellationToken cancellationToken)
        => await AnalyzeAsync(image, contentType, "INE", cancellationToken);

    public async Task<OcrIneResponse> AnalyzeAsync(Stream image, string contentType, string documentType, CancellationToken cancellationToken)
    {
        if (!LicenseOcrParsers.IsSupportedSelector(documentType)) throw new ArgumentException("Tipo de documento no soportado.", nameof(documentType));
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(30), timeProvider ?? TimeProvider.System);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        OcrIneResponse Parse(string text) => documentType == "INE"
            ? (text.Contains("LICENCIA", StringComparison.OrdinalIgnoreCase)
                ? OcrResultFields.Finish(new(), documentState: "NO_SOPORTADO") : parser.Parse(text))
            : LicenseOcrParsers.Parse(text, documentType);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var first = Parse(await documentIntelligence.AnalyzeReadTextAsync(image, contentType, timeout.Token));
            timeout.Token.ThrowIfCancellationRequested();
            if (first.EstadoDocumento == "NO_SOPORTADO") return first;
            if (!first.RequiereRevision || !image.CanSeek) return first;

            try
            {
                image.Position = 0;
                await using var prepared = await PrepareRetryImageAsync(image, timeout.Token);
                var second = Parse(await documentIntelligence.AnalyzeReadTextAsync(prepared, "image/jpeg", timeout.Token));
                timeout.Token.ThrowIfCancellationRequested();
                var combined = documentType == "INE" ? CombineReadings(first, second) : CombineDocuments(first, second);
                logger.LogInformation("INE OCR second reading completed. MissingFieldsBefore={Before} MissingFieldsAfter={After}.",
                    first.CamposFaltantes.Count, combined.CamposFaltantes.Count);
                return combined;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                if (first.CamposEncontrados.Count == 0) throw new TimeoutException("OCR timed out without usable reading.");
                logger.LogWarning("INE OCR second reading exceeded the shared time budget; returning partial result.");
                return first;
            }
            catch (TimeoutException)
            {
                if (first.CamposEncontrados.Count == 0) throw;
                logger.LogWarning("INE OCR second reading timed out; returning partial result.");
                return first;
            }
            catch (DocumentIntelligenceException ex)
            {
                logger.LogWarning("INE OCR second reading unavailable. Code={Code} StatusCode={StatusCode}.", ex.Code, ex.UpstreamStatusCode);
                return first;
            }
            catch (HttpRequestException)
            {
                logger.LogWarning("INE OCR second reading failed to connect; returning partial result.");
                return first;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            throw new TimeoutException("INE OCR timed out.");
        }
    }

    public static async Task<MemoryStream> PrepareRetryImageAsync(Stream source, CancellationToken cancellationToken)
    {
        using var image = await Image.LoadAsync(source, cancellationToken);
        image.Mutate(x => x.AutoOrient());
        var maxSide = Math.Min(3200, Math.Max(1, (int)(Math.Max(image.Width, image.Height) * 0.8)));
        image.Mutate(x => x.Resize(new ResizeOptions { Size = new Size(maxSide, maxSide), Mode = ResizeMode.Max }));
        image.Metadata.ExifProfile = null;
        var prepared = new MemoryStream();
        try
        {
            await image.SaveAsJpegAsync(prepared, new JpegEncoder { Quality = 95 }, cancellationToken);
            prepared.Position = 0;
            return prepared;
        }
        catch
        {
            await prepared.DisposeAsync();
            throw;
        }
    }

    public static OcrIneResponse CombineReadings(OcrIneResponse first, OcrIneResponse second)
    {
        // Never combine competing identities or dates, even if the second reading is complete.
        var secondValues = OcrResultFields.Values(second);
        var conflicts = OcrResultFields.Values(first).Where(x => Conflict(x.Value, secondValues[x.Key])).Select(x => x.Key).ToArray();
        if (conflicts.Length > 0) return MarkConflicts(first, conflicts);

        var curp = first.Curp ?? second.Curp;
        var birthDate = first.FechaNacimiento ?? second.FechaNacimiento;
        if (curp != null && birthDate != null &&
            DateOnly.TryParseExact(birthDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) &&
            !string.Equals(curp.Substring(4, 6), date.ToString("yyMMdd", CultureInfo.InvariantCulture), StringComparison.Ordinal))
            return MarkConflicts(first, ["curp"]);

        var response = IneOcrParser.BuildResponse(
            first.Nombre ?? second.Nombre, first.PrimerApellido ?? second.PrimerApellido,
            first.SegundoApellido ?? second.SegundoApellido, first.Curp ?? second.Curp,
            birthDate);
        var states = new Dictionary<string,string>();
        var firstValues = OcrResultFields.Values(first);
        foreach (var (field, value) in OcrResultFields.Values(response))
        {
            var a = first.EstadoCampos.GetValueOrDefault(field, "AUSENTE");
            var b = second.EstadoCampos.GetValueOrDefault(field, "AUSENTE");
            states[field] = value is not null ? (firstValues[field] is not null ? a : b)
                : a == "AMBIGUO" || b == "AMBIGUO" ? "AMBIGUO" : a == "ILEGIBLE" || b == "ILEGIBLE" ? "ILEGIBLE" : "AUSENTE";
        }
        if (second.FechaNacimiento is not null && second.EstadoCampos.GetValueOrDefault("fechaNacimiento") == "LEIDO") states["fechaNacimiento"] = "LEIDO";
        return OcrResultFields.Finish(response, states, response.CamposEncontrados.Count == 0 ? "ILEGIBLE" : null);
    }

    private static OcrIneResponse CombineDocuments(OcrIneResponse first, OcrIneResponse second)
    {
        if (second.EstadoDocumento is "NO_SOPORTADO" or "ILEGIBLE") return first;
        var a = OcrResultFields.Values(first);
        var b = OcrResultFields.Values(second);
        var conflicts = a.Keys.Where(field => Conflict(a[field], b[field])).ToArray();
        if (first.VigenciaTipo != "NO_DETERMINADA" && second.VigenciaTipo != "NO_DETERMINADA" && first.VigenciaTipo != second.VigenciaTipo)
            conflicts = conflicts.Append("vigenciaTipo").ToArray();
        if (conflicts.Length > 0)
        {
            return MarkConflicts(first, conflicts);
        }
        // Choose a single complete reading for licenses; do not synthesize an identity across fronts.
        return second.CamposFaltantes.Count < first.CamposFaltantes.Count ? second : first;
    }

    private static OcrIneResponse MarkConflicts(OcrIneResponse r, IEnumerable<string> fields)
    {
        var states = r.EstadoCampos.ToDictionary(x => x.Key, x => x.Value);
        foreach (var field in fields)
        {
            states[field] = "AMBIGUO";
            switch (field)
            {
                case "nombre": r.Nombre = null; break;
                case "primerApellido": r.PrimerApellido = null; break;
                case "segundoApellido": r.SegundoApellido = null; break;
                case "curp": r.Curp = null; break;
                case "fechaNacimiento": r.FechaNacimiento = null; break;
                case "nombreCompleto": r.NombreCompleto = null; break;
                case "numeroLicencia": r.NumeroLicencia = null; break;
                case "tipoLicencia": r.TipoLicencia = null; break;
                case "autoridadEmisora": r.AutoridadEmisora = null; break;
                case "fechaExpedicion": r.FechaExpedicion = null; break;
                case "fechaVencimiento": r.FechaVencimiento = null; r.VigenciaTipo = "NO_DETERMINADA"; break;
                case "vigenciaTipo": r.VigenciaTipo = "NO_DETERMINADA"; r.FechaVencimiento = null; states["fechaVencimiento"] = "AMBIGUO"; break;
            }
        }
        return OcrResultFields.Finish(r, states);
    }

    private static bool Conflict(string? first, string? second) =>
        !string.IsNullOrWhiteSpace(first) && !string.IsNullOrWhiteSpace(second) &&
        CultureInfo.InvariantCulture.CompareInfo.Compare(first.Trim(), second.Trim(),
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) != 0;
}
