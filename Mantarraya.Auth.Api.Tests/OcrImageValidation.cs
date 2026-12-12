using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Processing;

// Opt-in integration check. Photos, expected values and raw OCR stay in ignored artifacts.
internal static class OcrImageValidation
{
    public static async Task PrepareImagesAsync(string[] args)
    {
        if (args.Length != 4) throw new ArgumentException("Usage: --prepare-ocr-images <input-directory> <output-directory> <max-side>");
        var maxSide = int.Parse(args[3]);
        Directory.CreateDirectory(args[2]);
        foreach (var path in Directory.GetFiles(args[1], "*.jpg").OrderBy(x => x))
        {
            using var image = await Image.LoadAsync(path);
            image.Mutate(x => x.AutoOrient().Resize(new ResizeOptions { Size = new Size(maxSide, maxSide), Mode = ResizeMode.Max }));
            await image.SaveAsJpegAsync(Path.Combine(args[2], Path.GetFileName(path)), new JpegEncoder { Quality = 95 });
            Console.WriteLine($"Prepared {Path.GetFileName(path)}: {image.Width}x{image.Height}");
        }
    }

    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length < 4)
        {
            Console.WriteLine("Usage: --ocr-images <images-directory> <artifacts-directory> <expected.json> [--replay | --api-url <url> --token-file <path> [--fallback] [--delay-seconds <seconds>]]");
            return 2;
        }

        var images = Directory.GetFiles(args[1], "*.jpg").OrderBy(x => x).ToArray();
        if (images.Length == 0) throw new InvalidOperationException("No JPG images found.");
        Directory.CreateDirectory(args[2]);
        var expected = JsonSerializer.Deserialize<OcrIneResponse>(await File.ReadAllTextAsync(args[3]))!;
        var apiUrl = Option("--api-url");
        var tokenFile = Option("--token-file");
        var delaySeconds = int.Parse(Option("--delay-seconds") ?? "0");
        var useFallback = args.Contains("--fallback");
        if (useFallback && apiUrl == null) throw new ArgumentException("--fallback validates the recovery policy through --api-url.");
        if (apiUrl != null && tokenFile == null) throw new ArgumentException("--api-url requires --token-file.");
        if (apiUrl != null && args.Contains("--replay")) throw new ArgumentException("API mode cannot replay Azure responses.");
        var secrets = new ValidationSecrets();
        if (!args.Contains("--replay") && apiUrl == null)
        {
            try
            {
                using var authTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                await secrets.GetSecretAsync("turnno-document-intelligence-endpoint", authTimeout.Token);
                await secrets.GetSecretAsync("turnno-document-intelligence-key", authTimeout.Token);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Azure authentication/configuration unavailable: {ex.GetType().Name}: {ex.Message}");
                await File.WriteAllTextAsync(Path.Combine(args[2], "authentication-failure.json"),
                    JsonSerializer.Serialize(new { testedAtUtc = DateTimeOffset.UtcNow, testedImages = 0, error = ex.GetType().Name }));
                return 2;
            }
        }
        var reports = new List<object>();
        var failures = 0;
        foreach (var image in images)
        {
            var name = Path.GetFileName(image);
            var rawPath = Path.Combine(args[2], name + ".azure.json");
            var stopwatch = Stopwatch.StartNew();
            try
            {
                OcrIneResponse result;
                var attempts = 1;
                if (apiUrl != null)
                {
                    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
                    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await File.ReadAllTextAsync(tokenFile!)).Trim());
                    await using var original = File.OpenRead(image);
                    result = await ReadApi(original, ".api.json");
                    if (useFallback && result.RequiereRevision)
                    {
                        await using var source = File.OpenRead(image);
                        await using var prepared = await IneOcrService.PrepareRetryImageAsync(source, CancellationToken.None);
                        try
                        {
                            var second = await ReadApi(prepared, ".retry.api.json");
                            result = IneOcrService.CombineReadings(result, second);
                            attempts++;
                        }
                        catch (HttpRequestException)
                        {
                            attempts++;
                        }
                    }

                    async Task<OcrIneResponse> ReadApi(Stream stream, string suffix)
                    {
                        if (delaySeconds > 0) await Task.Delay(TimeSpan.FromSeconds(delaySeconds));
                        using var form = new MultipartFormDataContent();
                        var fileContent = new StreamContent(stream);
                        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
                        form.Add(fileContent, "image", name);
                        using var response = await client.PostAsync(new Uri(new Uri(apiUrl), "/api/rag-turnno/ocr-ine"), form);
                        var body = await response.Content.ReadAsStringAsync();
                        await File.WriteAllTextAsync(Path.Combine(args[2], name + suffix), body);
                        response.EnsureSuccessStatusCode();
                        return JsonSerializer.Deserialize<OcrIneResponse>(body)!;
                    }
                }
                else
                {
                    string text;
                    if (args.Contains("--replay"))
                    {
                        using var raw = JsonDocument.Parse(await File.ReadAllTextAsync(rawPath));
                        var extractor = typeof(DocumentIntelligenceService).GetMethod("ExtractReadText", BindingFlags.NonPublic | BindingFlags.Static)!;
                        text = (string)extractor.Invoke(null, [raw.RootElement.GetProperty("analyzeResult")])!;
                    }
                    else
                    {
                        using var handler = new RecordingHandler(rawPath);
                        using var client = new HttpClient(handler);
                        var service = new DocumentIntelligenceService(new FixedHttpClientFactory(client), secrets);
                        await using var stream = File.OpenRead(image);
                        text = await service.AnalyzeReadTextAsync(stream, "image/jpeg", CancellationToken.None);
                    }

                    await File.WriteAllTextAsync(Path.Combine(args[2], name + ".ocr.txt"), text);
                    result = new IneOcrParser().Parse(text);
                }
                var mismatches = new List<string>();
                Compare("nombre", expected.Nombre, result.Nombre);
                Compare("primerApellido", expected.PrimerApellido, result.PrimerApellido);
                Compare("segundoApellido", expected.SegundoApellido, result.SegundoApellido);
                Compare("curp", expected.Curp, result.Curp);
                Compare("fechaNacimiento", expected.FechaNacimiento, result.FechaNacimiento);
                if (result.RequiereRevision) mismatches.Add("requiereRevision");
                if (mismatches.Count > 0) failures++;
                reports.Add(new { image = name, succeeded = mismatches.Count == 0, attempts, elapsedMs = stopwatch.ElapsedMilliseconds, mismatches, result });
                Console.WriteLine($"{(mismatches.Count == 0 ? "PASS" : "FAIL")} {name}: {string.Join(", ", mismatches)} ({attempts} attempt(s), {stopwatch.ElapsedMilliseconds} ms)");

                void Compare(string field, string? wanted, string? actual)
                {
                    if (!string.Equals(wanted, actual, StringComparison.Ordinal)) mismatches.Add(field);
                }
            }
            catch (Exception ex)
            {
                failures++;
                reports.Add(new { image = name, succeeded = false, error = ex.GetType().Name });
                Console.WriteLine($"FAIL {name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        var reportPath = Path.Combine(args[2], args.Contains("--replay") ? "replay-report.json" : "live-report.json");
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(new { testedAtUtc = DateTimeOffset.UtcNow, mode = apiUrl != null ? "api" : args.Contains("--replay") ? "replay" : "azure", fallback = useFallback, delaySeconds, failures, images = reports }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"{images.Length - failures}/{images.Length} images passed. Report: {reportPath}");
        return failures == 0 ? 0 : 1;

        string? Option(string name)
        {
            var index = Array.IndexOf(args, name);
            if (index < 0) return null;
            if (index + 1 >= args.Length) throw new ArgumentException($"Missing value for {name}.");
            return args[index + 1];
        }
    }

    private sealed class ValidationSecrets : ISecretProvider
    {
        private readonly SecretClient _vault = new(new Uri("https://kv-mantarraya.vault.azure.net/"),
            new DefaultAzureCredential(new DefaultAzureCredentialOptions { ExcludeManagedIdentityCredential = true }));
        private readonly Dictionary<string, string> _cache = new();
        public async Task<string> GetSecretAsync(string secretName, CancellationToken cancellationToken = default)
        {
            if (_cache.TryGetValue(secretName, out var cached)) return cached;
            var envName = secretName.EndsWith("endpoint") ? "TURNNO_OCR_ENDPOINT" : "TURNNO_OCR_KEY";
            var value = Environment.GetEnvironmentVariable(envName);
            if (string.IsNullOrWhiteSpace(value)) value = (await _vault.GetSecretAsync(secretName, cancellationToken: cancellationToken)).Value.Value;
            _cache[secretName] = value;
            return value;
        }
    }

    private sealed class RecordingHandler(string rawPath) : DelegatingHandler(new HttpClientHandler())
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (request.Method == HttpMethod.Get && response.StatusCode == HttpStatusCode.OK)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                using var document = JsonDocument.Parse(body);
                if (document.RootElement.GetProperty("status").GetString() == "succeeded")
                    await File.WriteAllTextAsync(rawPath, body, cancellationToken);
            }
            return response;
        }
    }
}
