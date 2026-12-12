using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Diagnostics;
using Azure;
using Azure.Identity;
using Microsoft.Data.SqlClient;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;

namespace Mantarraya.Auth.Api.Services;

public sealed class FaceEnrollmentService
{
    private const string EndpointSecret = "turnno-face-endpoint";
    private const string KeySecret = "turnno-face-key";
    private const string PersonGroupSecret = "turnno-face-person-group-id";
    private const string RecognitionModelSecret = "turnno-face-recognition-model";
    private const string DetectionModelSecret = "turnno-face-detection-model";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ISecretProvider _secretProvider;
    private readonly ITurnnoEmployeeBiometricsRepository _biometricsRepository;
    private readonly FaceEnrollmentOptions _options;
    private readonly ILogger<FaceEnrollmentService> _logger;

    public FaceEnrollmentService(
        IHttpClientFactory httpClientFactory,
        ISecretProvider secretProvider,
        ITurnnoEmployeeBiometricsRepository biometricsRepository,
        IConfiguration configuration,
        ILogger<FaceEnrollmentService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _secretProvider = secretProvider;
        _biometricsRepository = biometricsRepository;
        _options = new FaceEnrollmentOptions
        {
            PollingIntervalSeconds = ReadPositiveInt(configuration["AzureFace:PollingIntervalSeconds"], 2),
            TrainingTimeoutSeconds = ReadPositiveInt(configuration["AzureFace:TrainingTimeoutSeconds"], 60)
        };
        _logger = logger;
    }

    public async Task<FaceEnrollmentResponse> EnrollAsync(
        long employeeId,
        FaceEnrollmentImages images,
        CancellationToken cancellationToken)
    {
        var stage = "EMPLOYEE_BIOMETRIC_READ";
        var traceId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
        var canMarkFailed = false;
        try
        {
            var record = await _biometricsRepository.GetAsync(employeeId, cancellationToken);
            if (record is null)
            {
                throw new FaceEnrollmentValidationException(
                    "FACE_EMPLOYEE_NOT_FOUND",
                    "El EmployeeId no existe en TURNNO.",
                    employeeId,
                    HttpStatusCode.NotFound);
            }

            if (string.Equals(record.EnrollmentStatus, "ENROLLED", StringComparison.OrdinalIgnoreCase))
            {
                throw new FaceEnrollmentAlreadyCompletedException(employeeId);
            }

            canMarkFailed = true;

            if (!record.HasBiometricRelation)
            {
                stage = "EMPLOYEE_BIOMETRIC_PENDING_SAVE";
                record = await _biometricsRepository.UpsertAsync(
                    employeeId,
                    null,
                    null,
                    "PENDING",
                    null,
                    cancellationToken);
            }

            var configuration = await LoadConfigurationAsync(value => stage = value, cancellationToken);
            stage = "AZURE_PERSON_GROUP";
            await EnsurePersonGroupAsync(configuration, cancellationToken);

            var personId = record.AzurePersonId;
            if (string.IsNullOrWhiteSpace(personId))
            {
                stage = "AZURE_PERSON_CREATE";
                personId = await CreatePersonAsync(configuration, employeeId, cancellationToken);
            }

            stage = "EMPLOYEE_BIOMETRIC_AZURE_SAVE";
            await _biometricsRepository.UpsertAsync(
                employeeId,
                personId,
                configuration.PersonGroupId,
                "ENROLLING",
                null,
                cancellationToken);

            stage = "AZURE_FACE_FRONTAL";
            await AddPersistedFaceAsync(configuration, personId, images.Frontal, "frontal", cancellationToken);
            stage = "AZURE_FACE_DERECHA";
            await AddPersistedFaceAsync(configuration, personId, images.Derecha, "derecha", cancellationToken);
            stage = "AZURE_FACE_IZQUIERDA";
            await AddPersistedFaceAsync(configuration, personId, images.Izquierda, "izquierda", cancellationToken);

            stage = "AZURE_TRAIN_START";
            await TrainAsync(configuration, cancellationToken);
            stage = "AZURE_TRAIN_STATUS";
            await WaitForTrainingAsync(configuration, cancellationToken);

            stage = "EMPLOYEE_BIOMETRIC_ENROLLED_SAVE";
            await _biometricsRepository.UpdateStatusAsync(
                employeeId,
                "ENROLLED",
                DateTime.UtcNow,
                cancellationToken);

            return new FaceEnrollmentResponse
            {
                Success = true,
                EmployeeId = employeeId,
                EnrollmentStatus = "ENROLLED",
                Code = "ENROLLMENT_COMPLETED",
                Message = "Enrolamiento biométrico completado."
            };
        }
        catch (FaceEnrollmentAlreadyCompletedException)
        {
            // An already enrolled employee must not be changed to FAILED.
            throw;
        }
        catch (FaceEnrollmentValidationException ex)
        {
            ex.Diagnostics = CreateDiagnostics(ex, stage, traceId);
            LogFailure(employeeId, ex.Code, ex.Diagnostics);
            throw;
        }
        catch (FaceEnrollmentException ex)
        {
            ex.Diagnostics = CreateDiagnostics(ex, stage, traceId);
            LogFailure(employeeId, ex.Code, ex.Diagnostics);
            if (canMarkFailed) await MarkFailedSafelyAsync(employeeId, cancellationToken);
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (canMarkFailed) await MarkFailedSafelyAsync(employeeId, cancellationToken);
            var code = stage.StartsWith("KEY_VAULT_", StringComparison.Ordinal) ? "FACE_KEY_VAULT_ERROR" : ex switch
            {
                RequestFailedException or AuthenticationFailedException => "FACE_KEY_VAULT_ERROR",
                SqlException => "FACE_SQL_ERROR",
                UriFormatException or ArgumentException => "FACE_CONFIGURATION_INVALID",
                HttpRequestException => "FACE_NETWORK_ERROR",
                JsonException => "FACE_AZURE_RESPONSE_INVALID",
                _ => "FACE_ENROLLMENT_FAILED"
            };
            var diagnostics = CreateDiagnostics(ex, stage, traceId);
            LogFailure(employeeId, code, diagnostics);
            throw new FaceEnrollmentUpstreamException(
                code,
                $"No fue posible completar el enrolamiento biométrico. Etapa: {stage}. Referencia: {traceId}.",
                employeeId,
                HttpStatusCode.BadGateway,
                ex) { Diagnostics = diagnostics };
        }
    }

    private async Task<FaceConfiguration> LoadConfigurationAsync(Action<string> setStage, CancellationToken cancellationToken)
    {
        setStage("KEY_VAULT_ENDPOINT");
        var endpoint = await _secretProvider.GetSecretAsync(EndpointSecret, cancellationToken);
        setStage("KEY_VAULT_KEY");
        var key = await _secretProvider.GetSecretAsync(KeySecret, cancellationToken);
        setStage("KEY_VAULT_PERSON_GROUP_ID");
        var personGroupId = await _secretProvider.GetSecretAsync(PersonGroupSecret, cancellationToken);
        setStage("KEY_VAULT_RECOGNITION_MODEL");
        var recognitionModel = await _secretProvider.GetSecretAsync(RecognitionModelSecret, cancellationToken);
        setStage("KEY_VAULT_DETECTION_MODEL");
        var detectionModel = await _secretProvider.GetSecretAsync(DetectionModelSecret, cancellationToken);

        setStage("FACE_CONFIGURATION_VALIDATE");
        if (!Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) ||
            string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(personGroupId) ||
            string.IsNullOrWhiteSpace(recognitionModel) || string.IsNullOrWhiteSpace(detectionModel))
        {
            throw new FaceEnrollmentUpstreamException("FACE_CONFIGURATION_INVALID",
                "La configuración de Azure Face es inválida.", null, HttpStatusCode.BadGateway);
        }

        return new FaceConfiguration(endpoint.Trim(), key, personGroupId.Trim(), recognitionModel.Trim(), detectionModel.Trim());
    }

    private async Task EnsurePersonGroupAsync(FaceConfiguration configuration, CancellationToken cancellationToken)
    {
        var response = await SendAsync(configuration, HttpMethod.Get, $"/persongroups/{Uri.EscapeDataString(configuration.PersonGroupId)}", null, cancellationToken, allowNotFound: true);
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            response.Dispose();
            return;
        }

        response.Dispose();
        var body = JsonSerializer.Serialize(new
        {
            name = configuration.PersonGroupId,
            recognitionModel = configuration.RecognitionModel
        });
        using var createResponse = await SendAsync(
            configuration,
            HttpMethod.Put,
            $"/persongroups/{Uri.EscapeDataString(configuration.PersonGroupId)}?recognitionModel={Uri.EscapeDataString(configuration.RecognitionModel)}",
            new StringContent(body, Encoding.UTF8, "application/json"),
            cancellationToken);
    }

    private async Task<string> CreatePersonAsync(FaceConfiguration configuration, long employeeId, CancellationToken cancellationToken)
    {
        var body = JsonSerializer.Serialize(new { name = $"Employee {employeeId}", userData = employeeId.ToString() });
        using var response = await SendAsync(
            configuration,
            HttpMethod.Post,
            $"/persongroups/{Uri.EscapeDataString(configuration.PersonGroupId)}/persons",
            new StringContent(body, Encoding.UTF8, "application/json"),
            cancellationToken);
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        if (!document.RootElement.TryGetProperty("personId", out var personId) || string.IsNullOrWhiteSpace(personId.GetString()))
        {
            throw new FaceEnrollmentUpstreamException("FACE_PERSON_INVALID", "Azure Face no devolvió PersonId.", employeeId, HttpStatusCode.BadGateway);
        }

        return personId.GetString()!;
    }

    private async Task AddPersistedFaceAsync(
        FaceConfiguration configuration,
        string personId,
        FaceImage image,
        string position,
        CancellationToken cancellationToken)
    {
        using var content = new ByteArrayContent(image.Content);
        // Azure Face's persisted-face endpoint accepts the image as a binary
        // stream. Sending image/jpeg can be rejected with 415/BadArgument even
        // when the bytes themselves are a valid JPEG.
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var response = await SendAsync(
            configuration,
            HttpMethod.Post,
            $"/persongroups/{Uri.EscapeDataString(configuration.PersonGroupId)}/persons/{Uri.EscapeDataString(personId)}/persistedFaces?detectionModel={Uri.EscapeDataString(configuration.DetectionModel)}&userData={Uri.EscapeDataString(position)}",
            content,
            cancellationToken);
    }

    private async Task TrainAsync(FaceConfiguration configuration, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            configuration,
            HttpMethod.Post,
            $"/persongroups/{Uri.EscapeDataString(configuration.PersonGroupId)}/train",
            null,
            cancellationToken);
    }

    private async Task WaitForTrainingAsync(FaceConfiguration configuration, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddSeconds(_options.TrainingTimeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            using var response = await SendAsync(
                configuration,
                HttpMethod.Get,
                $"/persongroups/{Uri.EscapeDataString(configuration.PersonGroupId)}/training",
                null,
                cancellationToken);
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            var status = document.RootElement.TryGetProperty("status", out var statusElement)
                ? statusElement.GetString()
                : null;

            if (string.Equals(status, "succeeded", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (string.Equals(status, "failed", StringComparison.OrdinalIgnoreCase))
            {
                throw new FaceEnrollmentUpstreamException("FACE_TRAIN_FAILED", "Azure Face Training falló.", null, HttpStatusCode.BadGateway);
            }

            await Task.Delay(TimeSpan.FromSeconds(_options.PollingIntervalSeconds), cancellationToken);
        }

        throw new FaceEnrollmentTimeoutException();
    }

    private async Task<HttpResponseMessage> SendAsync(
        FaceConfiguration configuration,
        HttpMethod method,
        string path,
        HttpContent? content,
        CancellationToken cancellationToken,
        bool allowNotFound = false)
    {
        var client = _httpClientFactory.CreateClient();
        using var request = new HttpRequestMessage(method, BuildUri(configuration.Endpoint, path));
        request.Headers.Add("Ocp-Apim-Subscription-Key", configuration.Key);
        request.Content = content;
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.IsSuccessStatusCode || (allowNotFound && response.StatusCode == HttpStatusCode.NotFound))
        {
            return response;
        }

        var status = response.StatusCode;
        var retryAfter = response.Headers.RetryAfter?.Delta?.TotalSeconds;
        var providerCode = await ReadProviderErrorCodeAsync(response, cancellationToken);
        response.Dispose();
        throw new FaceEnrollmentUpstreamException(
            status == (HttpStatusCode)429 ? "FACE_AZURE_THROTTLED" : "FACE_AZURE_ERROR",
            status == (HttpStatusCode)429 ? "Azure Face está temporalmente saturado." : "Azure Face devolvió un error.",
            null,
            status == (HttpStatusCode)429 ? HttpStatusCode.TooManyRequests : HttpStatusCode.BadGateway,
            retryAfterSeconds: retryAfter)
        {
            Diagnostics = new FaceEnrollmentDiagnostics { UpstreamStatus = (int)status, ProviderCode = providerCode }
        };
    }

    private static async Task<string?> ReadProviderErrorCodeAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        // Read only a bounded error document and expose its controlled code, never
        // its message/body (which can contain input or other sensitive content).
        try
        {
            using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var buffer = new byte[8193];
            var length = 0;
            while (length < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken);
                if (read == 0) break;
                length += read;
            }
            if (length > 8192) return null;
            using var document = JsonDocument.Parse(buffer.AsMemory(0, length));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.Object ||
                !error.TryGetProperty("code", out var code) || code.ValueKind != JsonValueKind.String) return null;
            return SafeProviderCode(code.GetString());
        }
        catch (Exception ex) when (ex is JsonException or IOException or HttpRequestException)
        {
            return null;
        }
    }

    private static string? SafeProviderCode(string? code) => code is { Length: > 0 and <= 64 } &&
        code.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.') ? code : null;

    private static FaceEnrollmentDiagnostics CreateDiagnostics(Exception ex, string stage, string traceId)
    {
        var upstream = (ex as FaceEnrollmentException)?.Diagnostics;
        return new FaceEnrollmentDiagnostics
        {
            TraceId = traceId,
            Stage = stage,
            ErrorType = ex.GetType().Name,
            UpstreamStatus = upstream?.UpstreamStatus ?? (ex as RequestFailedException)?.Status,
            ProviderCode = upstream?.ProviderCode ?? SafeProviderCode((ex as RequestFailedException)?.ErrorCode),
            SqlErrorNumber = (ex as SqlException)?.Number
        };
    }

    private void LogFailure(long employeeId, string code, FaceEnrollmentDiagnostics diagnostics) =>
        _logger.LogError("Face enrollment failed for EmployeeId {EmployeeId}. TraceId {TraceId}; Stage {Stage}; Code {Code}; ErrorType {ErrorType}; UpstreamStatus {UpstreamStatus}; ProviderCode {ProviderCode}; SqlErrorNumber {SqlErrorNumber}.",
            employeeId, diagnostics.TraceId, diagnostics.Stage, code, diagnostics.ErrorType,
            diagnostics.UpstreamStatus, diagnostics.ProviderCode, diagnostics.SqlErrorNumber);

    private async Task MarkFailedSafelyAsync(long employeeId, CancellationToken cancellationToken)
    {
        try
        {
            await _biometricsRepository.UpdateStatusAsync(employeeId, "FAILED", null, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError("Unable to persist FAILED status for EmployeeId {EmployeeId}. ErrorType {ErrorType}; SqlErrorNumber {SqlErrorNumber}.",
                employeeId, ex.GetType().Name, (ex as SqlException)?.Number);
        }
    }

    private static Uri BuildUri(string endpoint, string path)
    {
        var baseUri = endpoint.TrimEnd('/');
        if (!baseUri.EndsWith("/face/v1.0", StringComparison.OrdinalIgnoreCase))
        {
            baseUri += "/face/v1.0";
        }

        return new Uri(baseUri + path);
    }

    private static int ReadPositiveInt(string? value, int fallback)
    {
        return int.TryParse(value, out var parsed) && parsed > 0 ? parsed : fallback;
    }

    private sealed record FaceConfiguration(
        string Endpoint,
        string Key,
        string PersonGroupId,
        string RecognitionModel,
        string DetectionModel);
}

public sealed record FaceImage(byte[] Content, string ContentType);

public sealed record FaceEnrollmentImages(FaceImage Frontal, FaceImage Derecha, FaceImage Izquierda);

public class FaceEnrollmentException : Exception
{
    public FaceEnrollmentException(string code, string message, long? employeeId, HttpStatusCode statusCode, Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
        EmployeeId = employeeId;
        StatusCode = statusCode;
    }

    public string Code { get; }
    public long? EmployeeId { get; }
    public HttpStatusCode StatusCode { get; }
    public FaceEnrollmentDiagnostics? Diagnostics { get; internal set; }
}

public sealed class FaceEnrollmentValidationException : FaceEnrollmentException
{
    public FaceEnrollmentValidationException(string code, string message, long? employeeId, HttpStatusCode statusCode)
        : base(code, message, employeeId, statusCode)
    {
    }
}

public sealed class FaceEnrollmentAlreadyCompletedException : FaceEnrollmentException
{
    public FaceEnrollmentAlreadyCompletedException(long employeeId)
        : base("ENROLLMENT_ALREADY_COMPLETED", "El empleado ya se encuentra enrolado.", employeeId, HttpStatusCode.Conflict)
    {
    }
}

public sealed class FaceEnrollmentTimeoutException : FaceEnrollmentException
{
    public FaceEnrollmentTimeoutException()
        : base("FACE_TRAIN_TIMEOUT", "Azure Face Training excedió el tiempo configurado.", null, HttpStatusCode.GatewayTimeout)
    {
    }
}

public sealed class FaceEnrollmentUpstreamException : FaceEnrollmentException
{
    public FaceEnrollmentUpstreamException(
        string code,
        string message,
        long? employeeId,
        HttpStatusCode statusCode,
        Exception? innerException = null,
        double? retryAfterSeconds = null)
        : base(code, message, employeeId, statusCode, innerException)
    {
        RetryAfterSeconds = retryAfterSeconds;
    }

    public double? RetryAfterSeconds { get; }
}
