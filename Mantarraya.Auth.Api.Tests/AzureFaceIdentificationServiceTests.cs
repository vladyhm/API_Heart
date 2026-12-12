using System.Net;
using System.Text;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

internal static class AzureFaceIdentificationServiceTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("Face identification detects, identifies and resolves the enrolled employee", IdentifiesEmployee),
        ("Face identification rejects multiple faces before Identify", RejectsMultipleFaces),
        ("Face identification preserves Azure throttling metadata", PreservesThrottling),
        ("Face identification never sends a threshold or Azure secret from the client contract", UsesBackendConfiguration),
        ("Face identification reports exact configuration stage without exposing secret values", ReportsConfigurationStage)
    ];

    private static void IdentifiesEmployee()
    {
        var timings = new FaceTimingSession(null);
        using var timingScope = FaceDetectionTiming.Begin(timings);
        var fixture = new Fixture(
            "[{\"faceId\":\"face-1\",\"faceAttributes\":{\"qualityForRecognition\":\"high\"}}]",
            "[{\"faceId\":\"face-1\",\"candidates\":[{\"personId\":\"person-1\",\"confidence\":0.82}]}]",
            "{\"userData\":\"123\"}");
        var result = fixture.Service.IdentifyAsync(new FaceDetectionImage([1, 2, 3], "image/jpeg"), CancellationToken.None).GetAwaiter().GetResult();
        Check(result.Status == "IDENTIFIED" && result.EmployeeId == 123 && result.Confidence == 0.82 && result.ConfidenceThreshold == 0.70, "Identification response differs from contract.");
        Check(fixture.Handler.Paths.SequenceEqual(["/face/v1.0/detect", "/face/v1.0/identify", "/face/v1.0/persongroups/test-group/persons/person-1"]), "Azure call order is invalid.");
        Check(fixture.Handler.Bodies[1].Contains("\"maxNumOfCandidatesReturned\":1") && fixture.Handler.Bodies[1].Contains("\"confidenceThreshold\":0.7"), "Identify body omits controlled configuration.");
        Check(timings.Stages.Select(s => s.Stage).SequenceEqual([FaceTimingStage.Configuration, FaceTimingStage.Detect,
            FaceTimingStage.Identify, FaceTimingStage.PersonLookup]), "Real service timings missing or out of order.");
    }

    private static void RejectsMultipleFaces()
    {
        var fixture = new Fixture("[{\"faceId\":\"a\"},{\"faceId\":\"b\"}]");
        try { fixture.Service.IdentifyAsync(new FaceDetectionImage([1], "image/jpeg"), CancellationToken.None).GetAwaiter().GetResult(); throw new Exception("Multiple faces were accepted."); }
        catch (FaceDetectionException ex) { Check(ex.Code == "MULTIPLE_FACES" && ex.StatusCode == HttpStatusCode.BadRequest && fixture.Handler.Paths.Count == 1, "Multiple faces must stop before Identify."); }
    }

    private static void PreservesThrottling()
    {
        var fixture = new Fixture(HttpStatusCode.TooManyRequests);
        try { fixture.Service.IdentifyAsync(new FaceDetectionImage([1], "image/jpeg"), CancellationToken.None).GetAwaiter().GetResult(); throw new Exception("Throttle was accepted."); }
        catch (FaceDetectionException ex) { Check(ex.Code == "FACE_AZURE_THROTTLED" && ex.StatusCode == HttpStatusCode.TooManyRequests && ex.RetryAfterSeconds == 9, "Throttle mapping lost Retry-After."); }
    }

    private static void UsesBackendConfiguration()
    {
        var source = File.ReadAllText(Path.Combine(ProjectRoot(), "Mantarraya.Auth.Api", "Services", "AzureFaceIdentificationService.cs"));
        Check(source.Contains("turnno-face-confidence-threshold") && source.Contains("Ocp-Apim-Subscription-Key") && !source.Contains("Idempotency-Key"), "Server configuration or current scope changed.");
    }

    private static void ReportsConfigurationStage()
    {
        var handler = new Handler();
        var service = new AzureFaceIdentificationService(new Factory(new HttpClient(handler)), new FailingThresholdSecrets(),
            new ConfigurationBuilder().Build(), NullLogger<AzureFaceIdentificationService>.Instance);
        try
        {
            service.IdentifyAsync(new FaceDetectionImage([1], "image/jpeg"), CancellationToken.None).GetAwaiter().GetResult();
            throw new Exception("Missing threshold was accepted.");
        }
        catch (FaceDetectionException ex)
        {
            Check(ex.Code == "FACE_KEY_VAULT_ERROR" && ex.ConfigurationStage == "ConfidenceThresholdSecretName" &&
                ex.KeyVaultStatusCode == 404 && handler.Paths.Count == 0, "Configuration stage or early stop lost.");
            var safeResponse = System.Text.Json.JsonSerializer.Serialize(new FaceDetectionResponse
            {
                Status = "BLOCKED", Reason = ex.Code, ConfigurationStage = ex.ConfigurationStage, KeyVaultStatusCode = ex.KeyVaultStatusCode
            });
            Check(!safeResponse.Contains("private-provider-detail"), "Provider details leaked.");
        }
    }

    private sealed class FailingThresholdSecrets : ISecretProvider
    {
        public Task<string> GetSecretAsync(string name, CancellationToken cancellationToken = default) =>
            name == "turnno-face-confidence-threshold"
                ? Task.FromException<string>(new Azure.RequestFailedException(404, "private-provider-detail"))
                : new Secrets().GetSecretAsync(name, cancellationToken);
    }

    private static string ProjectRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && directory.Name != "Mantarraya.Auth.Api.Tests") directory = directory.Parent;
        return directory?.Parent?.FullName ?? throw new Exception("Project root not found.");
    }
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }

    private sealed class Fixture
    {
        public Handler Handler { get; }
        public AzureFaceIdentificationService Service { get; }
        public Fixture(params string[] bodies) : this(bodies.Select(body => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) }).ToArray()) { }
        public Fixture(HttpStatusCode status) : this(new HttpResponseMessage(status) { Content = new StringContent("{}"), Headers = { RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(9)) } }) { }
        private Fixture(params HttpResponseMessage[] responses)
        {
            Handler = new Handler(responses);
            var settings = new Dictionary<string, string?> { ["AzureFace:TimeoutSeconds"] = "15" };
            Service = new AzureFaceIdentificationService(new Factory(new HttpClient(Handler)), new Secrets(), new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), NullLogger<AzureFaceIdentificationService>.Instance);
        }
    }

    private sealed class Secrets : ISecretProvider
    {
        public Task<string> GetSecretAsync(string name, CancellationToken cancellationToken = default) => Task.FromResult(name switch
        {
            "turnno-face-endpoint" => "https://face.example.test",
            "turnno-face-key" => "test-key",
            "turnno-face-person-group-id" => "test-group",
            "turnno-face-recognition-model" => "recognition_04",
            "turnno-face-detection-model" => "detection_03",
            "turnno-face-confidence-threshold" => "0.70",
            _ => throw new Exception("Unexpected secret name.")
        });
    }

    private sealed class Factory(HttpClient client) : IHttpClientFactory { public HttpClient CreateClient(string name) => client; }
    private sealed class Handler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);
        public List<string> Paths { get; } = [];
        public List<string> Bodies { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Paths.Add(request.RequestUri!.AbsolutePath);
            Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));
            return _responses.Dequeue();
        }
    }
}
