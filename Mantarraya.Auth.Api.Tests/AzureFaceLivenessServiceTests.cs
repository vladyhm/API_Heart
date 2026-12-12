using System.Net;
using System.Text;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.Extensions.Configuration;

internal static class AzureFaceLivenessServiceTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("Azure Liveness uses a session image without receiving a kiosk photo", CreatesQueriesAndDeletesSession),
        ("Azure Liveness reports only sanitized pending states", DistinguishesPendingStates)
    ];

    private static void CreatesQueriesAndDeletesSession()
    {
        var handler = new RecordingHandler(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"sessionId\":\"session-1\",\"authToken\":\"temporary-token\"}") },
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"results\":{\"attempts\":[{\"attemptId\":2,\"attemptStatus\":\"Succeeded\",\"result\":{\"digest\":\"digest-1\",\"livenessDecision\":\"realface\",\"sessionImageId\":\"session-image-1\"}},{\"attemptId\":1,\"attemptStatus\":\"Failed\"}]}}") },
            new HttpResponseMessage(HttpStatusCode.NoContent));
        var service = new AzureFaceLivenessService(new FixedHttpClientFactory(new HttpClient(handler)), new Secrets(), new ConfigurationBuilder().Build());

        var session = service.CreateSessionAsync(3_000, CancellationToken.None).GetAwaiter().GetResult();
        var result = service.GetResultAsync(session.SessionId, CancellationToken.None).GetAwaiter().GetResult();
        service.DeleteSessionAsync(session.SessionId, CancellationToken.None).GetAwaiter().GetResult();

        Check(session.SessionId == "session-1" && session.AuthorizationToken == "temporary-token", "Session response was not parsed.");
        Check(result.IsRealFace && result.Digest == "digest-1" && result.SessionImageId == "session-image-1", "Liveness result was not parsed.");
        Check(handler.Requests.Count == 3, "Expected create, query and delete requests.");
        Check(handler.Requests[0].Method == HttpMethod.Post && handler.Requests[0].Path.EndsWith("/face/v1.2/detectLiveness-sessions", StringComparison.Ordinal), "Unexpected create route.");
        Check(handler.Requests[0].Body.Contains("Passive", StringComparison.Ordinal) && handler.Requests[0].Body.Contains("enableSessionImage", StringComparison.Ordinal), "Create did not constrain the Azure mode.");
        Check(!handler.Requests[0].Body.Contains("verifyImage", StringComparison.OrdinalIgnoreCase), "The server must not set a client-provided verify image.");
        Check(handler.Requests[0].Body.Contains("\"authTokenTimeToLiveInSeconds\":60", StringComparison.Ordinal), "Azure token TTL must meet the 60-second minimum.");
        Check(handler.Requests[1].Method == HttpMethod.Get && handler.Requests[2].Method == HttpMethod.Delete, "Session was not queried and deleted.");
    }

    private static void DistinguishesPendingStates()
    {
        var handler = new RecordingHandler(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"status\":\"NotStarted\",\"results\":{\"attempts\":[]}}") },
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"results\":{\"attempts\":[{\"attemptId\":1,\"attemptStatus\":\"NotStarted\"}]}}") },
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"results\":{\"attempts\":[{\"attemptId\":1,\"attemptStatus\":\"Running\"}]}}") });
        var service = new AzureFaceLivenessService(new FixedHttpClientFactory(new HttpClient(handler)), new Secrets(), new ConfigurationBuilder().Build());
        Check(service.GetResultAsync("session-1", CancellationToken.None).GetAwaiter().GetResult().PendingReason == "AZURE_NO_ATTEMPTS", "Missing attempts must be distinguishable.");
        Check(service.GetResultAsync("session-1", CancellationToken.None).GetAwaiter().GetResult().PendingReason == "AZURE_NOT_STARTED", "NotStarted must be distinguishable.");
        Check(service.GetResultAsync("session-1", CancellationToken.None).GetAwaiter().GetResult().PendingReason == "AZURE_RUNNING", "Running must be distinguishable.");
    }

    private sealed class Secrets : ISecretProvider
    {
        public Task<string> GetSecretAsync(string secretName, CancellationToken cancellationToken = default) =>
            Task.FromResult(secretName == "turnno-face-endpoint" ? "https://face.example.test/face/v1.0" : "test-key");
    }

    private sealed class RecordingHandler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);
        public List<(HttpMethod Method, string Path, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method, request.RequestUri!.AbsolutePath, request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken)));
            return _responses.Dequeue();
        }
    }

    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
}
