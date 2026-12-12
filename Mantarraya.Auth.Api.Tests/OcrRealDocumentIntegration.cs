using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging.Abstractions;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

// Corpus y transcripción por stdin: nunca persistir fotos, texto OCR ni valores personales.
internal static class OcrRealDocumentIntegration
{
    internal sealed record Input(string Path, string Type, Dictionary<string, string?> Expected, bool Focus = false);
    internal static async Task<int> RunAsync(string root, string environment)
    {
        var inputs = JsonSerializer.Deserialize<Input[]>(await Console.In.ReadToEndAsync(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        if (inputs.Length == 0 || inputs.Any(x => x.Expected.Count == 0 || !LicenseOcrParsers.IsSupportedSelector(x.Type)))
            throw new InvalidOperationException("Corpus vacío, selector inválido o sin transcripción revisada; no ejecutar OCR.");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = System.IO.Path.GetFullPath(root), EnvironmentName = environment,
            ApplicationName = typeof(AuthRepository).Assembly.GetName().Name
        });
        var secrets = new AzureKeyVaultSecretProvider(builder.Configuration);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await secrets.GetSecretAsync("turnno-document-intelligence-endpoint", timeout.Token);
            await secrets.GetSecretAsync("turnno-document-intelligence-key", timeout.Token);
            Console.WriteLine("PASS OCR secrets accessible; values suppressed.");
        }
        catch (Exception exception)
        {
            Console.WriteLine($"BLOCKED OCR secrets: {exception.GetType().Name}; details suppressed.");
            if (exception is Azure.RequestFailedException failed) Console.WriteLine($"Azure status={failed.Status}; code={failed.ErrorCode}.");
            return 2;
        }
        using var client = new HttpClient() { Timeout = TimeSpan.FromSeconds(35) };
        var documents = new DocumentIntelligenceService(new Factory(client), secrets);
        var reader = new IneOcrService(documents, new IneOcrParser(), NullLogger<IneOcrService>.Instance);
        using var host = new ApiHttpHarness(reader: reader);
        var failures = 0;
        foreach (var input in inputs)
        {
            var watch = Stopwatch.StartNew();
            try
            {
                await using Stream stream = input.Focus ? await FocusCard(input.Path) : File.OpenRead(input.Path);
                using var form = new MultipartFormDataContent();
                var file = new StreamContent(stream);
                file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
                form.Add(file, "image", "document.jpg");
                if (input.Type != "INE") form.Add(new StringContent(input.Type), "tipoDocumento");
                using var response = await host.Client.PostAsync("/api/rag-turnno/ocr-ine", form);
                Console.WriteLine($"{input.Type}: HTTP {(int)response.StatusCode}; elapsedMs={watch.ElapsedMilliseconds}.");
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                if (response.StatusCode != HttpStatusCode.OK)
                {
                    failures++;
                    if (json.RootElement.TryGetProperty("codigo", out var code)) Console.WriteLine($"FAIL controlled OCR code={code.GetString()}.");
                    continue;
                }
                var result = json.RootElement;
                Console.WriteLine($"documentState={result.GetProperty("estadoDocumento").GetString()}; review={result.GetProperty("requiereRevision").GetBoolean()}; validity={result.GetProperty("vigenciaTipo").GetString()}.");
                foreach (var field in result.GetProperty("estadoCampos").EnumerateObject())
                    Console.WriteLine($"fieldState {field.Name}={field.Value.GetString()}.");
                var mismatches = new List<string>();
                foreach (var field in input.Expected)
                {
                    var value = result.GetProperty(field.Key);
                    var actual = value.ValueKind == JsonValueKind.Null ? null : value.GetString();
                    if (actual != field.Value) mismatches.Add(field.Key);
                }
                if (mismatches.Count > 0) failures++;
                Console.WriteLine($"{(mismatches.Count == 0 ? "PASS" : "FAIL")} visual-transcription fields; mismatches={string.Join(',', mismatches)}; values suppressed.");
                if (input.Type == LicenseOcrParsers.Guerrero && (!result.GetProperty("requiereRevision").GetBoolean()
                    || result.GetProperty("nombre").ValueKind != JsonValueKind.Null || result.GetProperty("primerApellido").ValueKind != JsonValueKind.Null))
                {
                    failures++;
                    Console.WriteLine("FAIL Guerrero review/unsplit name contract.");
                }
            }
            catch (Exception exception)
            {
                failures++;
                Console.WriteLine($"FAIL {input.Type}: {exception.GetType().Name}; sensitive details suppressed.");
            }
        }
        Console.WriteLine($"OCR real images={inputs.Length}; failed={failures}; no SQL/no raw response files.");
        return failures == 0 ? 0 : 2;
    }
    private sealed class Factory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
    // Experimento opt-in sobre la foto de referencia: conservar todo el frente,
    // reducir fondo. No activa recorte automático en API ni guarda una imagen.
    private static async Task<MemoryStream> FocusCard(string path)
    {
        using var image = await SixLabors.ImageSharp.Image.LoadAsync(path);
        SixLabors.ImageSharp.Processing.ProcessingExtensions.Mutate(image, context =>
            SixLabors.ImageSharp.Processing.CropExtensions.Crop(context, new SixLabors.ImageSharp.Rectangle(
                (int)(image.Width * .04), (int)(image.Height * .15), (int)(image.Width * .85), (int)(image.Height * .72))));
        var output = new MemoryStream();
        await image.SaveAsync(output, new SixLabors.ImageSharp.Formats.Jpeg.JpegEncoder { Quality = 95 });
        output.Position = 0;
        return output;
    }
}
