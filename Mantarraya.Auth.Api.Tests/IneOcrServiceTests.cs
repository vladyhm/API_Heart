using System.Net;
using System.Text.Json;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

internal static class IneOcrServiceTests
{
    private const string Partial = "NOMBRE\nPEREZ\nPEREZ\nJUAN\nCURP PEPJ90O101HDFRRS09\nFECHA DE NACIMIENTO 01/01/1990";
    private const string Complete = "NOMBRE\nPEREZ\nPEREZ\nJUAN\nCURP PEPJ900101HDFRRS09\nFECHA DE NACIMIENTO 01/01/1990";

    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("Complete OCR does not send a second Azure request", CompleteDoesNotRetry),
        ("Guerrero name-only goal still rejects competing full names", GuerreroNameOnly),
        ("Partial CURP triggers one resized reading and recovers exact data", RecoversCurp),
        ("Incomplete retry does not trigger a third reading", IncompleteDoesNotLoop),
        ("Throttled retry preserves the first partial reading", FailedRetryKeepsPartial),
        ("Conflicting names are not combined across readings", ConflictingNames),
        ("Recovered CURP must agree with the known birth date", ConflictingCurpDate),
        ("OCR controller forwards Azure 429 and Retry-After", ControllerMapsThrottling),
        ("OCR forwards throttling during polling without retrying", PollingThrottling),
        ("Caller cancellation propagates instead of starting a second reading", CancellationPropagates),
        ("Retry image retains aspect ratio and caps the longest side at 3200", RetryImageSize)
    ];

    private static void CompleteDoesNotRetry()
    {
        var handler = new ReadHandler(Complete);
        using var image = Photo();
        var result = Reader(handler).AnalyzeAsync(image, "image/jpeg", CancellationToken.None).GetAwaiter().GetResult();
        Check(!result.RequiereRevision && handler.Posts == 1, "Complete reading should use one request.");
    }

    private static void GuerreroNameOnly()
    {
        const string reading = "GOBIERNO DEL ESTADO DE GUERRERO\nLA UNION DE ISIDORO MONTES DE OCA\nLICENCIA DE CONDUC\nPERSONA SINTETICA\nEXPEDICION: 01/01/2024\nCHOFER";
        var handler = new ReadHandler(reading, reading.Replace("PERSONA SINTETICA", "OTRA PERSONA"));
        using var image = Photo();
        var result = Reader(handler).AnalyzeAsync(image, "image/jpeg", LicenseOcrParsers.Guerrero, CancellationToken.None).GetAwaiter().GetResult();
        Check(result.NombreCompleto is null && result.EstadoCampos["nombreCompleto"] == "AMBIGUO" && handler.Posts == 2 && result.RequiereRevision && result.Nombre is null, "Name-only goal must not confirm competing identities");
    }

    private static void RecoversCurp()
    {
        var handler = new ReadHandler(Partial, Complete);
        using var image = Photo();
        var result = Reader(handler).AnalyzeAsync(image, "image/jpeg", CancellationToken.None).GetAwaiter().GetResult();
        Check(result.Curp == "PEPJ900101HDFRRS09" && result.Nombre == "JUAN" && result.FechaNacimiento == "1990-01-01", "Exact fields must be recovered.");
        Check(!result.RequiereRevision && result.CamposFaltantes.Count == 0, "Field status must be recomputed.");
        Check(handler.Posts == 2 && handler.SecondImageSize == new Size(1600, 800), "Retry should resize the same 2000x1000 image once.");
    }

    private static void IncompleteDoesNotLoop()
    {
        var handler = new ReadHandler(Partial, Partial);
        using var image = Photo();
        var result = Reader(handler).AnalyzeAsync(image, "image/jpeg", CancellationToken.None).GetAwaiter().GetResult();
        Check(result.Curp == null && result.RequiereRevision && handler.Posts == 2, "Unreadable CURP must remain partial after two attempts.");
    }

    private static void FailedRetryKeepsPartial()
    {
        var handler = new ReadHandler(Partial) { RejectPost = 2 };
        using var image = Photo();
        var result = Reader(handler).AnalyzeAsync(image, "image/jpeg", CancellationToken.None).GetAwaiter().GetResult();
        Check(result.Nombre == "JUAN" && result.Curp == null && result.RequiereRevision && handler.Posts == 2, "A failed retry must not discard the first reading.");
    }

    private static void ConflictingNames()
    {
        var first = new IneOcrParser().Parse(Partial);
        var second = new IneOcrParser().Parse(Complete.Replace("JUAN", "JOSE"));
        var result = IneOcrService.CombineReadings(first, second);
        Check(result.Curp == null && result.Nombre == null && result.RequiereRevision && result.EstadoCampos["nombre"] == "AMBIGUO", "Competing identities must not be combined or confirmed.");
    }

    private static void ConflictingCurpDate()
    {
        var first = new IneOcrParser().Parse(Partial);
        var second = new IneOcrParser().Parse(Complete.Replace("PEPJ900101", "PEPJ910101"));
        var result = IneOcrService.CombineReadings(first, second);
        Check(result.Curp == null && result.FechaNacimiento == "1990-01-01", "A recovered CURP with a different birth date must be rejected.");
    }

    private static void ControllerMapsThrottling()
    {
        var handler = new ReadHandler() { RejectPost = 1 };
        var controller = new RagTurnnoController(Reader(handler), new TurnnoEmployeesRepository(new StaticSecretProvider()), NullLogger<RagTurnnoController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        using var image = Photo();
        var request = new RagTurnnoController.OcrIneFormRequest
        {
            Image = new FormFile(image, 0, image.Length, "image", "ine.jpg") { Headers = new HeaderDictionary(), ContentType = "image/jpeg" }
        };
        var response = controller.OcrIne(request, CancellationToken.None).GetAwaiter().GetResult() as ObjectResult;
        Check(response?.StatusCode == 429 && controller.Response.Headers.RetryAfter == "45" && handler.Posts == 1,
            "Controller must return 429 with Retry-After, without resubmitting.");
    }

    private static void PollingThrottling()
    {
        var handler = new ReadHandler(Complete) { RejectPoll = true };
        using var image = Photo();
        try
        {
            Reader(handler).AnalyzeAsync(image, "image/jpeg", CancellationToken.None).GetAwaiter().GetResult();
            throw new InvalidOperationException("Expected upstream exception.");
        }
        catch (DocumentIntelligenceException ex)
        {
            Check(ex.UpstreamStatusCode == 429 && ex.RetryAfterSeconds == 45 && handler.Posts == 1, "Polling throttling must be forwarded.");
        }
    }

    private static void CancellationPropagates()
    {
        var handler = new ReadHandler(Complete);
        using var image = Photo();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        try
        {
            Reader(handler).AnalyzeAsync(image, "image/jpeg", cancellation.Token).GetAwaiter().GetResult();
            throw new InvalidOperationException("Expected cancellation.");
        }
        catch (OperationCanceledException)
        {
            Check(handler.Posts == 0, "Canceled requests must not upload images.");
        }
    }

    private static void RetryImageSize()
    {
        using var source = Photo(4000, 3000);
        using var prepared = IneOcrService.PrepareRetryImageAsync(source, CancellationToken.None).GetAwaiter().GetResult();
        var info = Image.Identify(prepared);
        Check(info.Width == 3200 && info.Height == 2400, "4000x3000 must become 3200x2400.");
    }

    private static IneOcrService Reader(ReadHandler handler) => new(
        new DocumentIntelligenceService(new FixedHttpClientFactory(new HttpClient(handler)), new StaticSecretProvider()),
        new IneOcrParser(), NullLogger<IneOcrService>.Instance);

    private static MemoryStream Photo(int width = 2000, int height = 1000)
    {
        using var bitmap = new Image<Rgb24>(width, height);
        var stream = new MemoryStream();
        bitmap.SaveAsJpeg(stream);
        stream.Position = 0;
        return stream;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class ReadHandler(params string[] texts) : HttpMessageHandler
    {
        public int Posts { get; private set; }
        public int RejectPost { get; init; }
        public bool RejectPoll { get; init; }
        public Size? SecondImageSize { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (request.Method == HttpMethod.Post)
            {
                Posts++;
                if (Posts == RejectPost) return Throttled();
                if (Posts == 2)
                {
                    var info = Image.Identify(await request.Content!.ReadAsByteArrayAsync(cancellationToken));
                    SecondImageSize = new Size(info.Width, info.Height);
                }
                if (Posts > texts.Length) throw new InvalidOperationException("Unexpected extra OCR attempt.");
                return new HttpResponseMessage(HttpStatusCode.Accepted) { Headers = { { "Operation-Location", "https://example.test/operation" } } };
            }
            if (RejectPoll) return Throttled();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { status = "succeeded", analyzeResult = new { content = texts[Posts - 1] } }))
            };
        }

        private static HttpResponseMessage Throttled() => new(HttpStatusCode.TooManyRequests) { Headers = { { "Retry-After", "45" } } };
    }
}
