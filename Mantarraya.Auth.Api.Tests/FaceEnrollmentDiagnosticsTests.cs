using System.Net;
using System.Text.Json;
using Azure;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

internal static class FaceEnrollmentDiagnosticsTests
{
    private const string Sensitive = "secret-value-and-biometric-buffer-do-not-expose";
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("Enrollment reports the exact Key Vault stage without leaking values", KeyVaultFailure),
        ("Enrollment identifies missing person group configuration", MissingSecret),
        ("Enrollment retains Azure status and controlled error code", AzureFailure),
        ("Enrollment diagnostics ignore sensitive Azure error messages", UnsafeProviderCode),
        ("Enrollment diagnostics tolerate malformed Azure error bodies", MalformedProviderBody),
        ("Enrollment diagnostics cap Azure error documents", OversizedProviderBody),
        ("Enrollment catches repository read failures without modifying unknown state", ReadFailure),
        ("Enrollment identifies failure saving Azure association", SaveFailure),
        ("Enrollment never marks an ENROLLED employee as FAILED", AlreadyEnrolled),
        ("Enrollment cancellation propagates without mutation or diagnostics", Cancellation),
        ("Enrollment rejects unsafe endpoint configuration before Azure calls", InvalidConfiguration),
        ("Successful enrollment still uploads three poses and completes without diagnostics", SuccessfulEnrollment)
    ];

    private static void KeyVaultFailure()
    {
        var fixture = new Fixture();
        fixture.Secrets.FailingName = "turnno-face-key";
        fixture.Secrets.Failure = new RequestFailedException(403, Sensitive, "Forbidden", null);
        var (status, body) = fixture.CallController();
        Check(status == 502 && body.Code == "FACE_KEY_VAULT_ERROR", "Key Vault error must reach HTTP.");
        Check(body.Diagnostics?.Stage == "KEY_VAULT_KEY" && body.Diagnostics.UpstreamStatus == 403 &&
            body.Diagnostics.ProviderCode == "Forbidden", "Exact secret stage and provider status required.");
        Check(fixture.Repo.Status == "FAILED" && fixture.Handler.Calls == 0, "Azure must not be called.");
        var json = JsonSerializer.Serialize(body);
        Check(!json.Contains(Sensitive) && !fixture.Logger.Entries.Any(x => x.Contains(Sensitive)), "Sensitive content leaked.");
        Check(fixture.Logger.Entries.Any(x => x.Contains(body.Diagnostics!.TraceId)), "HTTP/log correlation missing.");
    }

    private static void MissingSecret()
    {
        var fixture = new Fixture();
        fixture.Secrets.FailingName = "turnno-face-person-group-id";
        fixture.Secrets.Failure = new InvalidOperationException(Sensitive);
        var ex = fixture.Fail();
        Check(ex.Code == "FACE_KEY_VAULT_ERROR" && ex.Diagnostics?.Stage == "KEY_VAULT_PERSON_GROUP_ID", "Missing secret not identified.");
    }

    private static void AzureFailure() => VerifyAzureFailure(
        "{\"error\":{\"code\":\"InvalidSubscriptionKey\",\"message\":\"" + Sensitive + "\"}}", "InvalidSubscriptionKey");
    private static void UnsafeProviderCode() => VerifyAzureFailure(
        "{\"error\":{\"code\":\"Bearer secret value\",\"message\":\"" + Sensitive + "\"}}", null);
    private static void MalformedProviderBody() => VerifyAzureFailure("upstream html " + Sensitive, null);
    private static void OversizedProviderBody() => VerifyAzureFailure(new string('x', 9000), null);

    private static void VerifyAzureFailure(string content, string? expectedCode)
    {
        var fixture = new Fixture();
        fixture.Handler.ErrorContent = content;
        fixture.Handler.ErrorStatus = HttpStatusCode.TooManyRequests;
        var (status, body) = fixture.CallController();
        Check(status == 429 && body.Code == "FACE_AZURE_THROTTLED", "Azure failure semantics changed.");
        Check(fixture.Controller.Response.Headers.RetryAfter == "7", "Retry-After lost.");
        Check(body.Diagnostics?.Stage == "AZURE_PERSON_GROUP" && body.Diagnostics.UpstreamStatus == 429 &&
            body.Diagnostics.ProviderCode == expectedCode, "Provider diagnostics incorrect.");
        Check(!JsonSerializer.Serialize(body).Contains(Sensitive) && !fixture.Logger.Entries.Any(x => x.Contains(Sensitive)), "Error body leaked.");
    }

    private static void ReadFailure()
    {
        var fixture = new Fixture();
        fixture.Repo.ReadFailure = new InvalidOperationException(Sensitive);
        var ex = fixture.Fail();
        Check(ex.Diagnostics?.Stage == "EMPLOYEE_BIOMETRIC_READ" && fixture.Repo.Writes == 0, "Read failure altered state.");
    }

    private static void SaveFailure()
    {
        var fixture = new Fixture();
        fixture.Repo.SaveFailure = new InvalidOperationException(Sensitive);
        var ex = fixture.Fail();
        Check(ex.Diagnostics?.Stage == "EMPLOYEE_BIOMETRIC_AZURE_SAVE" && fixture.Handler.Calls == 2, "Association save stage incorrect.");
        Check(fixture.Repo.Status == "FAILED" && !ex.Message.Contains(Sensitive), "Failure must remain safe.");
    }

    private static void AlreadyEnrolled()
    {
        var fixture = new Fixture();
        fixture.Repo.Status = "ENROLLED";
        var (status, body) = fixture.CallController();
        Check(status == 409 && body.EnrollmentStatus == "ENROLLED" && fixture.Repo.Writes == 0 && fixture.Handler.Calls == 0,
            "ENROLLED guard must not mutate or contact Azure.");
    }

    private static void Cancellation()
    {
        var fixture = new Fixture();
        fixture.Repo.ReadFailure = new OperationCanceledException();
        try { fixture.Run(); throw new Exception("Cancellation was swallowed."); }
        catch (OperationCanceledException) { }
        Check(fixture.Repo.Writes == 0 && fixture.Logger.Entries.Count == 0, "Cancelled flow mutated/logged failure.");
    }

    private static void InvalidConfiguration()
    {
        var fixture = new Fixture();
        fixture.Secrets.Endpoint = "https://user:password@example.test/?key=secret";
        var ex = fixture.Fail();
        Check(ex.Code == "FACE_CONFIGURATION_INVALID" && ex.Diagnostics?.Stage == "FACE_CONFIGURATION_VALIDATE" &&
            fixture.Handler.Calls == 0, "Unsafe endpoint reached Azure.");
    }

    private static void SuccessfulEnrollment()
    {
        var fixture = new Fixture();
        var (status, body) = fixture.CallController();
        Check(status == 200 && body.Success && body.EnrollmentStatus == "ENROLLED" && body.Diagnostics == null,
            "Success contract changed.");
        Check(fixture.Handler.Calls == 7 && fixture.Repo.Status == "ENROLLED", "Success pipeline incomplete.");
        Check(!JsonSerializer.Serialize(body).Contains("diagnostics"), "Success should omit diagnostics.");
        Check(fixture.Handler.BinaryRequests == 3 && fixture.Handler.BinaryContentTypes.All(x => x == "application/octet-stream"),
            "Persisted-face uploads must use the Azure binary media type.");
    }

    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    private sealed class Fixture
    {
        public FakeSecrets Secrets { get; } = new();
        public FakeRepository Repo { get; } = new();
        public FakeHandler Handler { get; } = new();
        public CaptureLogger Logger { get; } = new();
        public FaceEnrollmentService Service { get; }
        public RagTurnnoController Controller { get; }
        private static readonly FaceImage Image = new(new byte[] { 1, 2, 3 }, "image/jpeg");
        public Fixture()
        {
            Service = new FaceEnrollmentService(new FixedHttpClientFactory(new HttpClient(Handler)), Secrets, Repo,
                new ConfigurationBuilder().Build(), Logger);
            var ocr = new IneOcrService(new DocumentIntelligenceService(new FixedHttpClientFactory(new HttpClient(Handler)), Secrets),
                new IneOcrParser(), NullLogger<IneOcrService>.Instance);
            Controller = new RagTurnnoController(ocr, new TurnnoEmployeesRepository(Secrets), Service, NullLogger<RagTurnnoController>.Instance)
            { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        }
        public FaceEnrollmentResponse Run() => Service.EnrollAsync(1, new(Image, Image, Image), CancellationToken.None).GetAwaiter().GetResult();
        public FaceEnrollmentException Fail()
        {
            try { Run(); }
            catch (FaceEnrollmentException ex) { return ex; }
            throw new Exception("Expected enrollment failure.");
        }
        public (int?, FaceEnrollmentResponse) CallController()
        {
            IFormFile Photo(string pose) => new FormFile(new MemoryStream(Image.Content), 0, Image.Content.Length, pose, pose + ".jpeg")
            { Headers = new HeaderDictionary(), ContentType = "image/jpeg" };
            var result = Controller.FaceEnrollmentService(new RagTurnnoController.FaceEnrollmentFormRequest
            { EmployeeId = 1, Frontal = Photo("frontal"), Derecha = Photo("derecha"), Izquierda = Photo("izquierda") }, CancellationToken.None)
                .GetAwaiter().GetResult() as ObjectResult ?? throw new Exception("Object response required.");
            return (result.StatusCode, (FaceEnrollmentResponse)result.Value!);
        }
    }

    private sealed class FakeSecrets : ISecretProvider
    {
        public string? FailingName { get; set; }
        public Exception? Failure { get; set; }
        public string Endpoint { get; set; } = "https://face.example.test";
        public Task<string> GetSecretAsync(string name, CancellationToken cancellationToken = default)
        {
            if (name == FailingName) throw Failure!;
            return Task.FromResult(name switch
            {
                "turnno-face-endpoint" => Endpoint,
                "turnno-face-key" => Sensitive,
                "turnno-face-person-group-id" => "test-group",
                "turnno-face-recognition-model" => "recognition_04",
                "turnno-face-detection-model" => "detection_03",
                _ => throw new Exception("Unexpected secret.")
            });
        }
    }

    private sealed class FakeRepository : ITurnnoEmployeeBiometricsRepository
    {
        public string Status { get; set; } = "PENDING";
        public int Writes { get; private set; }
        public Exception? ReadFailure { get; set; }
        public Exception? SaveFailure { get; set; }
        public Task<EmployeeBiometricRecord?> GetAsync(long id, CancellationToken cancellationToken) =>
            ReadFailure == null ? Task.FromResult<EmployeeBiometricRecord?>(new() { EmployeeId = id, EnrollmentStatus = Status }) :
            Task.FromException<EmployeeBiometricRecord?>(ReadFailure);
        public Task<EmployeeBiometricRecord?> GetStatusAsync(long id, CancellationToken cancellationToken) => GetAsync(id, cancellationToken);
        public Task<EmployeeBiometricRecord> UpsertAsync(long id, string? person, string? group, string status, DateTime? date, CancellationToken cancellationToken)
        {
            if (SaveFailure != null) throw SaveFailure;
            Writes++; Status = status;
            return Task.FromResult(new EmployeeBiometricRecord { EmployeeId = id, AzurePersonId = person, PersonGroupId = group, EnrollmentStatus = status });
        }
        public Task<EmployeeBiometricRecord> UpdateStatusAsync(long id, string status, DateTime? date, CancellationToken cancellationToken)
        {
            Writes++; Status = status;
            return Task.FromResult(new EmployeeBiometricRecord { EmployeeId = id, EnrollmentStatus = status, EnrollmentDate = date });
        }
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public int BinaryRequests { get; private set; }
        public List<string?> BinaryContentTypes { get; } = new();
        public string? ErrorContent { get; set; }
        public HttpStatusCode ErrorStatus { get; set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            if (request.RequestUri?.AbsolutePath.Contains("/persistedFaces", StringComparison.OrdinalIgnoreCase) == true)
            {
                BinaryRequests++;
                BinaryContentTypes.Add(request.Content?.Headers.ContentType?.MediaType);
            }
            if (ErrorContent != null)
            {
                var error = new HttpResponseMessage(ErrorStatus) { Content = new StringContent(ErrorContent) };
                error.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
                return Task.FromResult(error);
            }
            var body = Calls switch { 2 => "{\"personId\":\"test-person\"}", 7 => "{\"status\":\"succeeded\"}", _ => "{}" };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    private sealed class CaptureLogger : ILogger<FaceEnrollmentService>
    {
        public List<string> Entries { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        { Entries.Add(formatter(state, exception)); Check(exception == null, "Unfiltered exception logging is forbidden."); }
    }
}
