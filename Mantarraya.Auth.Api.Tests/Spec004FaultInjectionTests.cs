using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

internal static class Spec004FaultInjectionTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("SPEC004 FaultHarness rejects malformed Foundry structured JSON", RejectsMalformedJson),
        ("SPEC004 FaultHarness classifies Foundry HTTP 429", ClassifiesRateLimit),
        ("SPEC004 FaultHarness reproduces Foundry timeout without retry", ReproducesTimeout),
        ("SPEC004 FaultHarness classifies Foundry HTTP 5xx", ClassifiesProviderFailure),
        ("SPEC004 FaultHarness maps isolated SQL connection failure safely", MapsSqlConnectionFailure)
    ];

    private static void RejectsMalformedJson()
    {
        using var client = CreateClient(new StubHandler(_ => Task.FromResult(Response(HttpStatusCode.OK,
            """{"output_text":"{malformed"}"""))));
        var classifier = CreateClassifier(client);
        Expect<JsonException>(() => classifier.ClassifyAsync("Pregunta sintética", CancellationToken.None).GetAwaiter().GetResult());
    }

    private static void ClassifiesRateLimit()
    {
        var handler = new StubHandler(_ => Task.FromResult(Response((HttpStatusCode)429, "{}")));
        using var client = CreateClient(handler);
        var classifier = CreateClassifier(client);
        try
        {
            classifier.ClassifyAsync("Pregunta sintética", CancellationToken.None).GetAwaiter().GetResult();
            throw new Exception("HTTP 429 was not rejected.");
        }
        catch (RagChatProviderException exception) when (exception.StatusCode == 429 && exception.Code == "FOUNDRY_RATE_LIMITED")
        {
            if (handler.Requests != 1) throw new Exception("The 429 scenario must make one request and never retry automatically.");
        }
    }

    private static void ReproducesTimeout()
    {
        var handler = new StubHandler(async cancellationToken =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return Response(HttpStatusCode.OK, "{}");
        });
        using var client = CreateClient(handler);
        client.Timeout = TimeSpan.FromMilliseconds(75);
        var classifier = CreateClassifier(client);
        Expect<OperationCanceledException>(() => classifier.ClassifyAsync("Pregunta sintética", CancellationToken.None).GetAwaiter().GetResult());
        if (handler.Requests != 1) throw new Exception("The timeout scenario must make one request and never retry automatically.");
    }

    private static void ClassifiesProviderFailure()
    {
        var handler = new StubHandler(_ => Task.FromResult(Response(HttpStatusCode.ServiceUnavailable, "{}")));
        using var client = CreateClient(handler);
        var classifier = CreateClassifier(client);
        try
        {
            classifier.ClassifyAsync("Pregunta sintética", CancellationToken.None).GetAwaiter().GetResult();
            throw new Exception("HTTP 5xx was not rejected.");
        }
        catch (RagChatProviderException exception) when (exception.StatusCode == 503 && exception.Code == "FOUNDRY_UNAVAILABLE")
        {
            if (handler.Requests != 1) throw new Exception("The 5xx scenario must make one request and never retry automatically.");
        }
    }

    private static void MapsSqlConnectionFailure()
    {
        // Host loopback port 1 is used only to force a local connection refusal; no shared DB is contacted.
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Sql:ConnectionString"] = "Server=127.0.0.1,1;Initial Catalog=FaroChatHarness;Integrated Security=True;Encrypt=False;TrustServerCertificate=True;Connect Timeout=1;ConnectRetryCount=0;Application Name=SPEC004-FaultHarness"
        }).Build();
        var repository = new RagMarVirtualRepository(configuration);
        var classifier = new NeverCalledClassifier();
        var controller = new RagMarVirtualController(repository, new ScreenRegistrationRepository(configuration), classifier, NullLogger<RagMarVirtualController>.Instance);
        var context = new DefaultHttpContext();
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(JwtRegisteredClaimNames.Sub, Guid.NewGuid().ToString()),
            new Claim("applicationId", "B412433E-F36B-1410-89C1-007ABD9C3A9B")
        ], "SPEC004-FaultHarness"));
        controller.ControllerContext = new ControllerContext { HttpContext = context };

        var result = controller.Chat(new RagChatRequest("Pregunta sintética", null), CancellationToken.None).GetAwaiter().GetResult();
        if (result is not ObjectResult { StatusCode: StatusCodes.Status503ServiceUnavailable, Value: RagChatApiError { Code: "ACCESS_DATA_UNAVAILABLE" } })
            throw new Exception("An isolated SQL connection failure did not map to the safe unavailable response.");
        if (classifier.Calls != 0)
            throw new Exception("Foundry must not be called after the SQL authorization check fails.");
    }

    private static HttpClient CreateClient(HttpMessageHandler handler) => new(handler)
    {
        BaseAddress = new Uri("https://foundry.test/openai/v1/")
    };

    private static FoundryRagChatIntentClassifier CreateClassifier(HttpClient client) => new(client,
        Options.Create(new RagChatFoundryOptions { ApiKey = "test-only", Model = "faro-chat" }), RagMarVirtualFoundryTests.Credential());

    private static HttpResponseMessage Response(HttpStatusCode status, string body) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private static void Expect<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        throw new Exception($"Expected {typeof(TException).Name}.");
    }

    private sealed class StubHandler(Func<CancellationToken, Task<HttpResponseMessage>> responseFactory) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return responseFactory(cancellationToken);
        }
    }

    private sealed class NeverCalledClassifier : IRagChatIntentClassifier
    {
        public bool IsConfigured => true;
        public int Calls { get; private set; }
        public Task<RagChatAgentResponse> ClassifyAsync(string question, CancellationToken cancellationToken)
        {
            Calls++;
            throw new Exception("The classifier should not run in the isolated SQL failure scenario.");
        }
    }
}
