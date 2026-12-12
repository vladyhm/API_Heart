using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Mantarraya.Auth.Api.Models.Turnno;

namespace Mantarraya.Auth.Api.Services;

public sealed class AzureFaceIdentificationService
{
    private const string DefaultEndpointSecretName = "turnno-face-endpoint";
    private const string DefaultKeySecretName = "turnno-face-key";
    private const string DefaultPersonGroupSecretName = "turnno-face-person-group-id";
    private const string DefaultRecognitionModelSecretName = "turnno-face-recognition-model";
    private const string DefaultDetectionModelSecretName = "turnno-face-detection-model";
    private const string DefaultConfidenceThresholdSecretName = "turnno-face-confidence-threshold";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ISecretProvider _secretProvider;
    private readonly IConfiguration _configuration;
    private readonly ILogger<AzureFaceIdentificationService> _logger;

    public AzureFaceIdentificationService(
        IHttpClientFactory httpClientFactory,
        ISecretProvider secretProvider,
        IConfiguration configuration,
        ILogger<AzureFaceIdentificationService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _secretProvider = secretProvider;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<FaceIdentificationResult> IdentifyAsync(FaceDetectionImage image, CancellationToken cancellationToken)
        => await IdentifyAsync(cancellationToken, configuration => DetectSingleFaceAsync(configuration, image, cancellationToken));

    /// <summary>
    /// Identifies exclusively from the ephemeral Azure Liveness session image.
    /// The image is never downloaded, persisted or returned to the kiosk.
    /// </summary>
    public async Task<FaceIdentificationResult> IdentifyFromSessionImageAsync(string sessionImageId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sessionImageId))
            throw new FaceDetectionException("SESSION_IMAGE_REQUIRED", "La sesión no contiene imagen para identificar.", HttpStatusCode.BadGateway);
        return await IdentifyAsync(cancellationToken, configuration => DetectSingleFaceFromSessionImageAsync(configuration, sessionImageId, cancellationToken));
    }

    private async Task<FaceIdentificationResult> IdentifyAsync(CancellationToken cancellationToken, Func<FaceConfiguration, Task<string?>> detect)
    {
        var configuration = await FaceDetectionTiming.MeasureAsync(FaceTimingStage.Configuration,
            () => LoadConfigurationAsync(cancellationToken));
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(configuration.TimeoutSeconds));
            var faceId = await FaceDetectionTiming.MeasureAsync(FaceTimingStage.Detect,
                () => detect(configuration));
            if (faceId is null)
            {
                return FaceIdentificationResult.NotIdentified("NO_FACE", configuration.ConfidenceThreshold);
            }

            var candidate = await FaceDetectionTiming.MeasureAsync(FaceTimingStage.Identify,
                () => IdentifyCandidateAsync(configuration, faceId, timeout.Token));
            if (candidate is null)
            {
                return FaceIdentificationResult.NotIdentified("NOT_ENROLLED", configuration.ConfidenceThreshold);
            }

            var employeeId = await FaceDetectionTiming.MeasureAsync(FaceTimingStage.PersonLookup,
                () => ResolveEmployeeIdAsync(configuration, candidate.PersonId, timeout.Token));
            if (!employeeId.HasValue)
            {
                return FaceIdentificationResult.NotIdentified("NO_UNIQUE_CANDIDATE", configuration.ConfidenceThreshold);
            }

            return new FaceIdentificationResult("IDENTIFIED", null, employeeId, candidate.Confidence, configuration.ConfidenceThreshold);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            throw new FaceDetectionException("FACE_AZURE_TIMEOUT", "Azure Face excedió el tiempo configurado.", HttpStatusCode.GatewayTimeout, innerException: ex);
        }
        catch (FaceDetectionException)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            throw new FaceDetectionException("FACE_AZURE_NETWORK", "No fue posible comunicarse con Azure Face.", HttpStatusCode.BadGateway, innerException: ex);
        }
        catch (JsonException ex)
        {
            throw new FaceDetectionException("FACE_AZURE_RESPONSE_INVALID", "Azure Face devolvió una respuesta no válida.", HttpStatusCode.BadGateway, innerException: ex);
        }
        catch (Exception ex) when (ex is ArgumentException or UriFormatException)
        {
            throw new FaceDetectionException("FACE_CONFIGURATION_INVALID", "La configuración de Azure Face es inválida.", HttpStatusCode.BadGateway, innerException: ex);
        }
    }

    private async Task<FaceConfiguration> LoadConfigurationAsync(CancellationToken cancellationToken)
    {
        try
        {
            var endpoint = await GetSecretAsync("EndpointSecretName", DefaultEndpointSecretName, cancellationToken);
            var key = await GetSecretAsync("KeySecretName", DefaultKeySecretName, cancellationToken);
            var personGroupId = await GetSecretAsync("PersonGroupSecretName", DefaultPersonGroupSecretName, cancellationToken);
            var recognitionModel = await GetSecretAsync("RecognitionModelSecretName", DefaultRecognitionModelSecretName, cancellationToken);
            var detectionModel = await GetSecretAsync("DetectionModelSecretName", DefaultDetectionModelSecretName, cancellationToken);
            var thresholdValue = await GetSecretAsync("ConfidenceThresholdSecretName", DefaultConfidenceThresholdSecretName, cancellationToken);

            if (!Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) ||
                string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(personGroupId) ||
                string.IsNullOrWhiteSpace(recognitionModel) || string.IsNullOrWhiteSpace(detectionModel) ||
                !double.TryParse(thresholdValue, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var threshold) ||
                threshold is < 0 or > 1)
            {
                throw new FaceDetectionException("FACE_CONFIGURATION_INVALID", "La configuración de Azure Face es inválida.", HttpStatusCode.BadGateway);
            }

            var timeoutSeconds = ReadPositiveInt(_configuration["AzureFace:TimeoutSeconds"], 15);
            return new FaceConfiguration(endpoint.Trim(), key, personGroupId.Trim(), recognitionModel.Trim(), detectionModel.Trim(), threshold, timeoutSeconds);
        }
        catch (FaceDetectionException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new FaceDetectionException("FACE_KEY_VAULT_ERROR", "No fue posible obtener la configuración segura de Azure Face.", HttpStatusCode.BadGateway, innerException: ex);
        }
    }

    private async Task<string?> DetectSingleFaceAsync(FaceConfiguration configuration, FaceDetectionImage image, CancellationToken cancellationToken)
    {
        using var content = new ByteArrayContent(image.Content);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var response = await SendAsync(configuration, HttpMethod.Post,
            $"/detect?returnFaceId=true&returnFaceAttributes=qualityForRecognition&recognitionModel={Uri.EscapeDataString(configuration.RecognitionModel)}&detectionModel={Uri.EscapeDataString(configuration.DetectionModel)}",
            content, cancellationToken);
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new JsonException("Face Detect did not return an array.");
        if (document.RootElement.GetArrayLength() == 0) return null;
        if (document.RootElement.GetArrayLength() != 1)
            throw new FaceDetectionException("MULTIPLE_FACES", "La captura debe contener un único rostro.", HttpStatusCode.BadRequest);

        var detectedFace = document.RootElement[0];
        if (!detectedFace.TryGetProperty("faceId", out var faceId) || string.IsNullOrWhiteSpace(faceId.GetString()))
            throw new JsonException("Face Detect did not return faceId.");
        if (!detectedFace.TryGetProperty("faceAttributes", out var attributes) ||
            !attributes.TryGetProperty("qualityForRecognition", out var quality) ||
            (quality.GetString() is not ("medium" or "high")))
            throw new FaceDetectionException("QUALITY_INSUFFICIENT", "La calidad de la captura es insuficiente.", HttpStatusCode.BadRequest);
        return faceId.GetString();
    }

    private async Task<string?> DetectSingleFaceFromSessionImageAsync(FaceConfiguration configuration, string sessionImageId, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new { sessionImageId });
        using var response = await SendAsync(configuration, HttpMethod.Post,
            $"/face/v1.2/detect?_overload=detectFromSessionImageId&returnFaceId=true&returnFaceAttributes=qualityForRecognition&recognitionModel={Uri.EscapeDataString(configuration.RecognitionModel)}&detectionModel={Uri.EscapeDataString(configuration.DetectionModel)}",
            new StringContent(payload, Encoding.UTF8, "application/json"), cancellationToken, useProvidedFaceVersion: true);
        return await ParseSingleFaceAsync(response, cancellationToken);
    }

    private static async Task<string?> ParseSingleFaceAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new JsonException("Face Detect did not return an array.");
        if (document.RootElement.GetArrayLength() == 0) return null;
        if (document.RootElement.GetArrayLength() != 1)
            throw new FaceDetectionException("MULTIPLE_FACES", "La captura debe contener un único rostro.", HttpStatusCode.BadRequest);

        var detectedFace = document.RootElement[0];
        if (!detectedFace.TryGetProperty("faceId", out var faceId) || string.IsNullOrWhiteSpace(faceId.GetString()))
            throw new JsonException("Face Detect did not return faceId.");
        if (!detectedFace.TryGetProperty("faceAttributes", out var attributes) ||
            !attributes.TryGetProperty("qualityForRecognition", out var quality) ||
            (quality.GetString() is not ("medium" or "high")))
            throw new FaceDetectionException("QUALITY_INSUFFICIENT", "La calidad de la captura es insuficiente.", HttpStatusCode.BadRequest);
        return faceId.GetString();
    }

    private async Task<FaceCandidate?> IdentifyCandidateAsync(FaceConfiguration configuration, string faceId, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new
        {
            personGroupId = configuration.PersonGroupId,
            faceIds = new[] { faceId },
            maxNumOfCandidatesReturned = 1,
            confidenceThreshold = configuration.ConfidenceThreshold,
            recognitionModel = configuration.RecognitionModel
        });
        using var response = await SendAsync(configuration, HttpMethod.Post, "/identify", new StringContent(payload, Encoding.UTF8, "application/json"), cancellationToken);
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() != 1) throw new JsonException("Face Identify response is invalid.");
        var candidates = document.RootElement[0].GetProperty("candidates");
        if (candidates.ValueKind != JsonValueKind.Array || candidates.GetArrayLength() == 0) return null;
        if (candidates.GetArrayLength() != 1) throw new FaceDetectionException("NO_UNIQUE_CANDIDATE", "Azure Face devolvió una coincidencia ambigua.", HttpStatusCode.BadRequest);
        var candidate = candidates[0];
        if (!candidate.TryGetProperty("personId", out var personId) || string.IsNullOrWhiteSpace(personId.GetString()) ||
            !candidate.TryGetProperty("confidence", out var confidence) || !confidence.TryGetDouble(out var confidenceValue)) throw new JsonException("Face Identify candidate is invalid.");
        return new FaceCandidate(personId.GetString()!, confidenceValue);
    }

    private async Task<long?> ResolveEmployeeIdAsync(FaceConfiguration configuration, string personId, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(configuration, HttpMethod.Get,
            $"/persongroups/{Uri.EscapeDataString(configuration.PersonGroupId)}/persons/{Uri.EscapeDataString(personId)}", null, cancellationToken);
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        if (!document.RootElement.TryGetProperty("userData", out var userData) ||
            !long.TryParse(userData.GetString(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var employeeId) || employeeId <= 0)
        {
            _logger.LogWarning("Azure Face person metadata cannot be mapped to an EmployeeId.");
            return null;
        }
        return employeeId;
    }

    private async Task<HttpResponseMessage> SendAsync(FaceConfiguration configuration, HttpMethod method, string path, HttpContent? content, CancellationToken cancellationToken, bool useProvidedFaceVersion = false)
    {
        using var request = new HttpRequestMessage(method, BuildUri(configuration.Endpoint, path, useProvidedFaceVersion)) { Content = content };
        request.Headers.Add("Ocp-Apim-Subscription-Key", configuration.Key);
        var response = await _httpClientFactory.CreateClient("TurnnoFaceIdentification").SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.IsSuccessStatusCode) return response;
        var retryAfter = response.Headers.RetryAfter?.Delta?.TotalSeconds;
        var status = response.StatusCode;
        response.Dispose();
        throw new FaceDetectionException(status == HttpStatusCode.TooManyRequests ? "FACE_AZURE_THROTTLED" : "FACE_AZURE_ERROR",
            status == HttpStatusCode.TooManyRequests ? "Azure Face está temporalmente saturado." : "Azure Face devolvió un error.",
            status == HttpStatusCode.TooManyRequests ? HttpStatusCode.TooManyRequests : HttpStatusCode.BadGateway, retryAfter);
    }

    private async Task<string> GetSecretAsync(string setting, string fallback, CancellationToken cancellationToken)
    {
        try
        {
            return await _secretProvider.GetSecretAsync(
                _configuration[$"AzureFace:{setting}"]?.Trim() is { Length: > 0 } name ? name : fallback,
                cancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            int? status = ex is Azure.RequestFailedException requestFailed ? requestFailed.Status : null;
            // Solo etapa constante, tipo y status; nunca el mensaje/valor del proveedor.
            _logger.LogWarning("Face configuration failed. Stage={Stage} ErrorType={ErrorType} KeyVaultStatus={Status}",
                setting, ex.GetType().Name, status);
            throw new FaceDetectionException("FACE_KEY_VAULT_ERROR", "No fue posible obtener la configuración segura de Azure Face.",
                HttpStatusCode.BadGateway, innerException: ex, configurationStage: setting, keyVaultStatusCode: status);
        }
    }

    private static Uri BuildUri(string endpoint, string path, bool useProvidedFaceVersion = false)
    {
        var baseUri = endpoint.TrimEnd('/');
        if (baseUri.EndsWith("/face/v1.0", StringComparison.OrdinalIgnoreCase)) baseUri = baseUri[..^"/face/v1.0".Length];
        if (baseUri.EndsWith("/face/v1.2", StringComparison.OrdinalIgnoreCase)) baseUri = baseUri[..^"/face/v1.2".Length];
        if (!useProvidedFaceVersion) baseUri += "/face/v1.0";
        return new Uri(baseUri + path);
    }

    private static int ReadPositiveInt(string? value, int fallback) => int.TryParse(value, out var parsed) && parsed > 0 ? parsed : fallback;

    private sealed record FaceConfiguration(string Endpoint, string Key, string PersonGroupId, string RecognitionModel, string DetectionModel, double ConfidenceThreshold, int TimeoutSeconds);
    private sealed record FaceCandidate(string PersonId, double Confidence);
}

public sealed class FaceDetectionException : Exception
{
    public FaceDetectionException(string code, string message, HttpStatusCode statusCode, double? retryAfterSeconds = null, Exception? innerException = null,
        string? configurationStage = null, int? keyVaultStatusCode = null)
        : base(message, innerException)
    {
        Code = code;
        StatusCode = statusCode;
        RetryAfterSeconds = retryAfterSeconds;
        ConfigurationStage = configurationStage;
        KeyVaultStatusCode = keyVaultStatusCode;
    }

    public string Code { get; }
    public HttpStatusCode StatusCode { get; }
    public double? RetryAfterSeconds { get; }
    public string? ConfigurationStage { get; }
    public int? KeyVaultStatusCode { get; }
}

public sealed class FaceDetectionInputException : Exception
{
    public FaceDetectionInputException(string code, string message, HttpStatusCode statusCode)
        : base(message)
    {
        Code = code;
        StatusCode = statusCode;
    }

    public string Code { get; }
    public HttpStatusCode StatusCode { get; }
}
