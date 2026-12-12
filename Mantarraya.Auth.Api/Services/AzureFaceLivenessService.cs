using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Mantarraya.Auth.Api.Models.Turnno;

namespace Mantarraya.Auth.Api.Services;

/// <summary>
/// Minimal REST v1.2 adapter for the Azure Face Liveness lifecycle. It never
/// writes response bodies, images, authorization tokens, digests or signatures to logs.
/// </summary>
public sealed class AzureFaceLivenessService
{
    private const string EndpointSecretName = "turnno-face-endpoint";
    private const string KeySecretName = "turnno-face-key";
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ISecretProvider _secretProvider;
    private readonly IConfiguration _configuration;

    public AzureFaceLivenessService(IHttpClientFactory httpClientFactory, ISecretProvider secretProvider, IConfiguration configuration)
    {
        _httpClientFactory = httpClientFactory;
        _secretProvider = secretProvider;
        _configuration = configuration;
    }

    public async Task<AzureFaceLivenessSession> CreateSessionAsync(int remainingBudgetMs, CancellationToken cancellationToken)
    {
        var configuration = await LoadConfigurationAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, BuildUri(configuration.Endpoint, "/face/v1.2/detectLiveness-sessions"));
        request.Headers.Add("Ocp-Apim-Subscription-Key", configuration.Key);

        // The SDK is the only camera owner. Azure retains the session image only
        // until this session is deleted, so backend Identify can bind to realface.
        var payload = JsonSerializer.Serialize(new
        {
            livenessOperationMode = "Passive",
        // Azure Face v1.2 requires at least 60 seconds for this token. The kiosk's
        // 30-second attempt budget is enforced by the client; individual HTTP
        // operations retain a shorter 10-second transport timeout below.
            authTokenTimeToLiveInSeconds = 60,
            deviceCorrelationId = Guid.NewGuid(),
            enableSessionImage = true
        });
        request.Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");

        using var response = await SendAsync(request, remainingBudgetMs, cancellationToken);
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        var root = document.RootElement;
        var sessionId = GetRequiredString(root, "sessionId");
        var token = GetRequiredString(root, "authToken");
        return new AzureFaceLivenessSession(sessionId, token);
    }

    public async Task<AzureFaceLivenessResult> GetResultAsync(string sessionId, CancellationToken cancellationToken)
    {
        var configuration = await LoadConfigurationAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, BuildUri(configuration.Endpoint, $"/face/v1.2/detectLiveness-sessions/{Uri.EscapeDataString(sessionId)}"));
        request.Headers.Add("Ocp-Apim-Subscription-Key", configuration.Key);
        using var response = await SendAsync(request, 10_000, cancellationToken);
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        var root = document.RootElement;
        var results = root.TryGetProperty("results", out var value) && value.ValueKind == JsonValueKind.Object ? value : default;
        var attempts = results.ValueKind == JsonValueKind.Object && results.TryGetProperty("attempts", out var attemptValues) && attemptValues.ValueKind == JsonValueKind.Array
            ? attemptValues : default;
        if (attempts.ValueKind != JsonValueKind.Array || attempts.GetArrayLength() == 0)
            return AzureFaceLivenessResult.PendingNoAttempts;

        // Azure may return attempts in descending order; use the highest attemptId.
        var execution = attempts.EnumerateArray()
            .OrderByDescending(attempt => attempt.TryGetProperty("attemptId", out var id) && id.TryGetInt32(out var number) ? number : 0)
            .First();
        if (GetOptionalString(execution, "attemptStatus") is "NotStarted")
            return AzureFaceLivenessResult.PendingNotStarted;
        if (GetOptionalString(execution, "attemptStatus") is "Running")
            return AzureFaceLivenessResult.PendingRunning;
        var result = execution.TryGetProperty("result", out var resultValue) && resultValue.ValueKind == JsonValueKind.Object ? resultValue : default;
        if (result.ValueKind != JsonValueKind.Object)
            return new AzureFaceLivenessResult(false, null, null, null);
        var digest = GetOptionalString(result, "digest");
        var livenessDecision = GetOptionalString(result, "livenessDecision");
        var sessionImageId = GetOptionalString(result, "sessionImageId");
        return new AzureFaceLivenessResult(false, digest, livenessDecision, sessionImageId);
    }

    public async Task DeleteSessionAsync(string sessionId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return;
        var configuration = await LoadConfigurationAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Delete, BuildUri(configuration.Endpoint, $"/face/v1.2/detectLiveness-sessions/{Uri.EscapeDataString(sessionId)}"));
        request.Headers.Add("Ocp-Apim-Subscription-Key", configuration.Key);
        using var response = await SendAsync(request, 10_000, cancellationToken);
    }

    private async Task<FaceConfiguration> LoadConfigurationAsync(CancellationToken cancellationToken)
    {
        try
        {
            var endpoint = await _secretProvider.GetSecretAsync(_configuration["AzureFace:EndpointSecretName"]?.Trim() is { Length: > 0 } endpointName ? endpointName : EndpointSecretName, cancellationToken);
            var key = await _secretProvider.GetSecretAsync(_configuration["AzureFace:KeySecretName"]?.Trim() is { Length: > 0 } keyName ? keyName : KeySecretName, cancellationToken);
            if (!Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo) || string.IsNullOrWhiteSpace(key))
                throw new FaceDetectionException("FACE_CONFIGURATION_INVALID", "La configuración de Azure Face es inválida.", HttpStatusCode.BadGateway);
            return new FaceConfiguration(endpoint.Trim(), key);
        }
        catch (FaceDetectionException) { throw; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new FaceDetectionException("FACE_KEY_VAULT_ERROR", "No fue posible obtener la configuración segura de Azure Face.", HttpStatusCode.BadGateway, innerException: ex);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, int remainingBudgetMs, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(Math.Clamp(remainingBudgetMs, 1, 10_000)));
        HttpResponseMessage response;
        try { response = await _httpClientFactory.CreateClient("TurnnoFaceLiveness").SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new FaceDetectionException("FACE_AZURE_TIMEOUT", "Azure Face excedió el presupuesto disponible.", HttpStatusCode.GatewayTimeout);
        }
        if (response.IsSuccessStatusCode) return response;
        var status = response.StatusCode;
        var retryAfter = response.Headers.RetryAfter?.Delta?.TotalSeconds;
        response.Dispose();
        throw new FaceDetectionException(status == HttpStatusCode.TooManyRequests ? "FACE_AZURE_THROTTLED" : "FACE_AZURE_ERROR",
            status == HttpStatusCode.TooManyRequests ? "Azure Face está temporalmente saturado." : "Azure Face devolvió un error.",
            status == HttpStatusCode.TooManyRequests ? HttpStatusCode.TooManyRequests : HttpStatusCode.BadGateway, retryAfter);
    }

    private static Uri BuildUri(string endpoint, string path)
    {
        var baseUri = endpoint.TrimEnd('/');
        if (baseUri.EndsWith("/face/v1.0", StringComparison.OrdinalIgnoreCase)) baseUri = baseUri[..^"/face/v1.0".Length];
        if (baseUri.EndsWith("/face/v1.2", StringComparison.OrdinalIgnoreCase)) baseUri = baseUri[..^"/face/v1.2".Length];
        return new Uri(baseUri + path);
    }

    private static string GetRequiredString(JsonElement element, string name) => GetOptionalString(element, name) ?? throw new JsonException($"Missing {name}.");
    private static string? GetOptionalString(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private sealed record FaceConfiguration(string Endpoint, string Key);
}

public sealed record AzureFaceLivenessSession(string SessionId, string AuthorizationToken);
public sealed record AzureFaceLivenessResult(bool IsPending, string? Digest, string? LivenessDecision, string? SessionImageId, string? PendingReason = null)
{
    public static AzureFaceLivenessResult PendingNoAttempts { get; } = new(true, null, null, null, "AZURE_NO_ATTEMPTS");
    public static AzureFaceLivenessResult PendingNotStarted { get; } = new(true, null, null, null, "AZURE_NOT_STARTED");
    public static AzureFaceLivenessResult PendingRunning { get; } = new(true, null, null, null, "AZURE_RUNNING");
    public bool IsRealFace => string.Equals(LivenessDecision, "realface", StringComparison.OrdinalIgnoreCase);
}
