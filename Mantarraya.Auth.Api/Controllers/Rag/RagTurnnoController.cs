using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Azure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;

namespace Mantarraya.Auth.Api.Controllers.Rag
{
    [ApiController]
    [Route("api/rag-turnno")]
    [ApiExplorerSettings(GroupName = "RAG-TURNNO")]
    [Authorize(Policy = RagTurnnoAccessPolicy.Name)]
    public sealed partial class RagTurnnoController : ControllerBase
    {
        private const long MaxImageBytes = 10 * 1024 * 1024;

        private static readonly HashSet<string> AllowedImageContentTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "image/jpeg",
            "image/png",
            "image/webp",
            "image/bmp"
        };

        private readonly IneOcrService _ineOcrService;
        private readonly TurnnoEmployeesRepository _turnnoEmployeesRepository;
        private readonly ITurnnoEmployeeBiometricsRepository? _turnnoEmployeeBiometricsRepository;
        private readonly FaceEnrollmentService? _faceEnrollmentService;
        private readonly AzureFaceIdentificationService? _azureFaceIdentificationService;
        private readonly ITurnnoEmployeeAttendanceRepository? _turnnoEmployeeAttendanceRepository;
        private readonly ILogger<RagTurnnoController> _logger;

        public RagTurnnoController(
            IneOcrService ineOcrService,
            TurnnoEmployeesRepository turnnoEmployeesRepository,
            ILogger<RagTurnnoController> logger)
            : this(ineOcrService, turnnoEmployeesRepository, null, null, null, null, logger)
        {
        }

        public RagTurnnoController(
            IneOcrService ineOcrService,
            TurnnoEmployeesRepository turnnoEmployeesRepository,
            FaceEnrollmentService? faceEnrollmentService,
            ILogger<RagTurnnoController> logger)
            : this(ineOcrService, turnnoEmployeesRepository, faceEnrollmentService, null, null, null, logger)
        {
        }

        public RagTurnnoController(
            IneOcrService ineOcrService,
            TurnnoEmployeesRepository turnnoEmployeesRepository,
            FaceEnrollmentService? faceEnrollmentService,
            ITurnnoEmployeeBiometricsRepository? turnnoEmployeeBiometricsRepository,
            ILogger<RagTurnnoController> logger)
            : this(ineOcrService, turnnoEmployeesRepository, faceEnrollmentService, turnnoEmployeeBiometricsRepository, null, null, logger)
        {
        }

        [ActivatorUtilitiesConstructor]
        public RagTurnnoController(
            IneOcrService ineOcrService,
            TurnnoEmployeesRepository turnnoEmployeesRepository,
            FaceEnrollmentService? faceEnrollmentService,
            ITurnnoEmployeeBiometricsRepository? turnnoEmployeeBiometricsRepository,
            AzureFaceIdentificationService? azureFaceIdentificationService,
            ITurnnoEmployeeAttendanceRepository? turnnoEmployeeAttendanceRepository,
            ILogger<RagTurnnoController> logger)
        {
            _ineOcrService = ineOcrService;
            _turnnoEmployeesRepository = turnnoEmployeesRepository;
            _faceEnrollmentService = faceEnrollmentService;
            _turnnoEmployeeBiometricsRepository = turnnoEmployeeBiometricsRepository;
            _azureFaceIdentificationService = azureFaceIdentificationService;
            _turnnoEmployeeAttendanceRepository = turnnoEmployeeAttendanceRepository;
            _logger = logger;
        }

        [HttpGet("employees/{employeeId:long}/biometric-status")]
        [Obsolete("Usar POST employees/biometric-status. GET continúa operativo hasta migrar y verificar todos los consumidores.")]
        [ProducesResponseType(typeof(EmployeeBiometricStatusResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public Task<IActionResult> GetEmployeeBiometricStatus(long employeeId, CancellationToken cancellationToken) =>
            QueryEmployeeBiometricStatus(employeeId, cancellationToken);

        [HttpPost("employees/biometric-status")]
        [Consumes("application/json")]
        [ProducesResponseType(typeof(EmployeeBiometricStatusResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public Task<IActionResult> PostEmployeeBiometricStatus([FromBody] EmployeeBiometricStatusRequest request, CancellationToken cancellationToken) =>
            QueryEmployeeBiometricStatus(request.EmployeeId!.Value, cancellationToken);

        private async Task<IActionResult> QueryEmployeeBiometricStatus(long employeeId, CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            var statusCode = StatusCodes.Status200OK;
            try
            {
                if (employeeId <= 0)
                {
                    statusCode = StatusCodes.Status400BadRequest;
                    return BadRequest(new { code = "EMPLOYEE_ID_INVALID", message = "EmployeeId debe ser mayor que cero.", traceId = HttpContext.TraceIdentifier });
                }

                if (_turnnoEmployeeBiometricsRepository is null)
                {
                    throw new InvalidOperationException("EmployeeBiometrics repository no está configurado.");
                }

                var record = await _turnnoEmployeeBiometricsRepository.GetStatusAsync(employeeId, cancellationToken);
                if (record is null)
                {
                    statusCode = StatusCodes.Status404NotFound;
                    return NotFound(new { code = "EMPLOYEE_NOT_FOUND", message = "EmployeeId no encontrado.", traceId = HttpContext.TraceIdentifier });
                }

                var status = string.IsNullOrWhiteSpace(record.EnrollmentStatus)
                    ? "NONE"
                    : record.EnrollmentStatus.Trim().ToUpperInvariant();
                if (status is not ("NONE" or "PENDING" or "FAILED" or "ENROLLING" or "ENROLLED"))
                {
                    statusCode = StatusCodes.Status500InternalServerError;
                    return StatusCode(statusCode, new { code = "BIOMETRIC_STATUS_INVALID", message = "El estado biométrico persistido no es válido.", traceId = HttpContext.TraceIdentifier });
                }

                var canEnroll = status is "NONE" or "PENDING" or "FAILED";
                return Ok(new EmployeeBiometricStatusResponse
                {
                    EmployeeId = record.EmployeeId,
                    Status = status,
                    CanEnroll = canEnroll,
                    Message = status == "ENROLLED" ? "El empleado ya se encuentra enrolado." : null
                });
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                statusCode = StatusCodes.Status499ClientClosedRequest;
                throw;
            }
            catch (Exception ex)
            {
                statusCode = StatusCodes.Status500InternalServerError;
                _logger.LogError("RAG-TURNNO biometric-status failed. ExceptionType={ExceptionType}.", ex.GetType().Name);
                return StatusCode(statusCode, new { code = "BIOMETRIC_STATUS_INTERNAL", message = "No fue posible consultar el estado biométrico.", traceId = HttpContext.TraceIdentifier });
            }
            finally
            {
                _logger.LogInformation("RAG-TURNNO {Method} biometric-status completed with {StatusCode} in {ElapsedMs} ms.", Request.Method, statusCode, stopwatch.ElapsedMilliseconds);
            }
        }

        [HttpPost("ocr-ine")]
        [RequestSizeLimit(MaxImageBytes)]
        [OcrMultipartSizeLimit]
        [ProducesResponseType(typeof(OcrIneResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
        [ProducesResponseType(StatusCodes.Status504GatewayTimeout)]
        [Consumes("multipart/form-data")]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxImageBytes)]
        public async Task<IActionResult> OcrIne([FromForm] OcrIneFormRequest request, CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            var statusCode = StatusCodes.Status200OK;

            try
            {
                if (!LicenseOcrParsers.IsSupportedSelector(request.TipoDocumento))
                    return BadRequest(new { mensaje = "tipoDocumento no es válido." });
                var image = request.Image;
                var validationResult = await ValidateImageAsync(image, cancellationToken);
                if (validationResult.Result != null)
                {
                    statusCode = StatusCodes.Status400BadRequest;
                    return validationResult.Result;
                }

                await using var imageStream = validationResult.ImageStream!;
                var response = await _ineOcrService.AnalyzeAsync(
                    imageStream,
                    image!.ContentType,
                    request.TipoDocumento ?? "INE",
                    cancellationToken);

                return Ok(response);
            }
            catch (TimeoutException ex)
            {
                statusCode = StatusCodes.Status504GatewayTimeout;
                _logger.LogError(ex, "RAG-TURNNO ocr-ine timed out.");
                return StatusCode(statusCode, new
                {
                    mensaje = "No fue posible procesar la INE en el tiempo esperado.",
                    codigo = "TURNNO_OCR_TIMEOUT",
                    traceId = HttpContext.TraceIdentifier
                });
            }
            catch (RequestFailedException ex)
            {
                statusCode = StatusCodes.Status500InternalServerError;
                _logger.LogError(ex, "RAG-TURNNO ocr-ine Key Vault request failed. StatusCode={StatusCode} ErrorCode={ErrorCode}.", ex.Status, ex.ErrorCode);
                return StatusCode(statusCode, new
                {
                    mensaje = "No fue posible obtener la configuración segura de OCR.",
                    codigo = "TURNNO_OCR_KEYVAULT",
                    azureStatusCode = ex.Status,
                    traceId = HttpContext.TraceIdentifier
                });
            }
            catch (DocumentIntelligenceException ex)
            {
                statusCode = ex.UpstreamStatusCode == StatusCodes.Status429TooManyRequests
                    ? StatusCodes.Status429TooManyRequests : StatusCodes.Status500InternalServerError;
                if (statusCode == StatusCodes.Status429TooManyRequests)
                    Response.Headers.RetryAfter = (ex.RetryAfterSeconds ?? 60).ToString(CultureInfo.InvariantCulture);
                _logger.LogError(ex, "RAG-TURNNO ocr-ine Document Intelligence failed. Code={Code} UpstreamStatusCode={UpstreamStatusCode}.", ex.Code, ex.UpstreamStatusCode);
                return StatusCode(statusCode, new
                {
                    mensaje = statusCode == StatusCodes.Status429TooManyRequests
                        ? "El servicio OCR alcanzó su límite de solicitudes. Espere antes de reintentar."
                        : "No fue posible procesar la INE.",
                    codigo = ex.Code,
                    azureStatusCode = ex.UpstreamStatusCode,
                    traceId = HttpContext.TraceIdentifier
                });
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                statusCode = StatusCodes.Status499ClientClosedRequest;
                throw;
            }
            catch (Exception ex)
            {
                statusCode = StatusCodes.Status500InternalServerError;
                _logger.LogError(ex, "RAG-TURNNO ocr-ine failed.");
                return StatusCode(statusCode, new
                {
                    mensaje = "No fue posible procesar la INE.",
                    codigo = "TURNNO_OCR_INTERNAL",
                    traceId = HttpContext.TraceIdentifier
                });
            }
            finally
            {
                _logger.LogInformation(
                    "RAG-TURNNO {Method} {Path} completed with {StatusCode} in {ElapsedMs} ms.",
                    Request.Method,
                    Request.Path,
                    statusCode,
                    stopwatch.ElapsedMilliseconds);
            }
        }

        [HttpPost("register-employee")]
        [RegisterEmployeePhoneModelStateFilter]
        [ProducesResponseType(typeof(RegisterEmployeeResponse), StatusCodes.Status201Created)]
        [ProducesResponseType(typeof(RegisterEmployeeResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(RegisterEmployeeResponse), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(RegisterEmployeeResponse), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> RegisterEmployee(
            [FromBody] RegisterEmployeeRequest request,
            CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            var statusCode = StatusCodes.Status201Created;
            int? resultCode = null;

            try
            {
                if (!TryValidateRegisterEmployeeRequest(request, out var birthDate, out var errorMessage))
                {
                    statusCode = StatusCodes.Status400BadRequest;
                    return BadRequest(new RegisterEmployeeResponse
                    {
                        EmployeeId = null,
                        ResultCode = 2,
                        ResultMessage = errorMessage
                    });
                }

                request = NormalizeRegisterEmployeeRequest(request);
                var response = await _turnnoEmployeesRepository.RegisterEmployeeAsync(
                    request,
                    birthDate,
                    cancellationToken);

                resultCode = response.ResultCode;
                statusCode = MapResultCodeToHttpStatus(response.ResultCode);

                return response.ResultCode switch
                {
                    0 => StatusCode(statusCode, response),
                    1 => Ok(response),
                    2 => BadRequest(response),
                    -1 => StatusCode(StatusCodes.Status500InternalServerError, response),
                    _ => StatusCode(StatusCodes.Status500InternalServerError, new RegisterEmployeeResponse
                    {
                        EmployeeId = null,
                        ResultCode = -1,
                        ResultMessage = "Resultado de registro no reconocido."
                    })
                };
            }
            catch (SqlException ex)
            {
                statusCode = StatusCodes.Status500InternalServerError;
                resultCode = -1;
                _logger.LogError(ex, "RAG-TURNNO register-employee SQL failure.");
                return StatusCode(statusCode, new RegisterEmployeeResponse
                {
                    EmployeeId = null,
                    ResultCode = -1,
                    ResultMessage = "No fue posible registrar el empleado."
                });
            }
            catch (Exception ex)
            {
                statusCode = StatusCodes.Status500InternalServerError;
                resultCode = -1;
                _logger.LogError(ex, "RAG-TURNNO register-employee failed.");
                return StatusCode(statusCode, new RegisterEmployeeResponse
                {
                    EmployeeId = null,
                    ResultCode = -1,
                    ResultMessage = "No fue posible registrar el empleado."
                });
            }
            finally
            {
                _logger.LogInformation(
                    "RAG-TURNNO {Method} {Path} completed with {StatusCode} and ResultCode {ResultCode} in {ElapsedMs} ms.",
                    Request.Method,
                    Request.Path,
                    statusCode,
                    resultCode,
                    stopwatch.ElapsedMilliseconds);
            }
        }

        [HttpPost("face-detection/identify")]
        [Consumes("multipart/form-data")]
        [ProducesResponseType(typeof(FaceDetectionResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(FaceDetectionResponse), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(FaceDetectionResponse), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(FaceDetectionResponse), StatusCodes.Status409Conflict)]
        [ProducesResponseType(typeof(FaceDetectionResponse), StatusCodes.Status413PayloadTooLarge)]
        [ProducesResponseType(typeof(FaceDetectionResponse), StatusCodes.Status429TooManyRequests)]
        [ProducesResponseType(typeof(FaceDetectionResponse), StatusCodes.Status502BadGateway)]
        [ProducesResponseType(typeof(FaceDetectionResponse), StatusCodes.Status504GatewayTimeout)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxImageBytes)]
        public async Task<IActionResult> IdentifyFace(
            [FromForm] FaceDetectionFormRequest request,
            CancellationToken cancellationToken)
        {
            try
            {
                var image = await FaceDetectionTiming.MeasureAsync(FaceTimingStage.ImageValidation,
                    () => ReadFaceDetectionImageAsync(request.Image, cancellationToken));
                if (_azureFaceIdentificationService is null || _turnnoEmployeeAttendanceRepository is null)
                {
                    throw new InvalidOperationException("Face detection services no están configurados.");
                }
                var identification = await _azureFaceIdentificationService.IdentifyAsync(image, cancellationToken);
                if (identification.Status != "IDENTIFIED" || !identification.EmployeeId.HasValue)
                {
                    FaceDetectionTiming.Outcome(identification.Status);
                    return Ok(ToFaceDetectionResponse(identification));
                }

                var now = DateTime.UtcNow;
                var recent = await FaceDetectionTiming.MeasureAsync(FaceTimingStage.SqlCooldown,
                    () => _turnnoEmployeeAttendanceRepository.GetRecentAsync(identification.EmployeeId.Value, now, cancellationToken));
                if (recent?.IsWithinCooldown == true)
                {
                    FaceDetectionTiming.Outcome("COOLDOWN");
                    return Conflict(ToCooldownResponse(identification, recent));
                }

                try
                {
                    var attendance = await FaceDetectionTiming.MeasureAsync(FaceTimingStage.SqlRegister,
                        () => _turnnoEmployeeAttendanceRepository.RegisterAsync(
                            identification.EmployeeId.Value,
                            now,
                            deviceId: null,
                            identificationConfidence: null,
                            cancellationToken: cancellationToken));
                    FaceDetectionTiming.Outcome("IDENTIFIED");
                    return Ok(new FaceDetectionResponse
                    {
                        Status = "IDENTIFIED",
                        EmployeeId = attendance.EmployeeId,
                        AttendanceId = attendance.AttendanceId,
                        AttendanceType = attendance.AttendanceType,
                        DeviceId = attendance.DeviceId,
                        AttendanceAtUtc = attendance.AttendanceAtUtc,
                        Confidence = identification.Confidence,
                        ConfidenceThreshold = identification.ConfidenceThreshold,
                        CooldownUntilUtc = attendance.AttendanceAtUtc.AddMinutes(3)
                    });
                }
                catch (SqlException ex) when (ex.Number == 51011)
                {
                    FaceDetectionTiming.Outcome("COOLDOWN");
                    var cooldown = await FaceDetectionTiming.MeasureAsync(FaceTimingStage.SqlCooldown,
                        () => _turnnoEmployeeAttendanceRepository.GetRecentAsync(identification.EmployeeId.Value, now, cancellationToken));
                    return Conflict(cooldown is null
                        ? ToFaceDetectionResponse(identification, "COOLDOWN")
                        : ToCooldownResponse(identification, cooldown));
                }
            }
            catch (FaceDetectionException ex)
            {
                FaceDetectionTiming.Outcome("BLOCKED");
                if (ex.StatusCode == HttpStatusCode.TooManyRequests && ex.RetryAfterSeconds.HasValue)
                {
                    Response.Headers.RetryAfter = Math.Ceiling(ex.RetryAfterSeconds.Value).ToString(CultureInfo.InvariantCulture);
                }
                return StatusCode((int)ex.StatusCode, new FaceDetectionResponse
                {
                    Status = "BLOCKED", Reason = ex.Code,
                    ConfigurationStage = ex.ConfigurationStage, KeyVaultStatusCode = ex.KeyVaultStatusCode
                });
            }
            catch (FaceDetectionInputException ex)
            {
                FaceDetectionTiming.Outcome("BLOCKED");
                return StatusCode((int)ex.StatusCode, new FaceDetectionResponse { Status = "BLOCKED", Reason = ex.Code });
            }
            catch (SqlException ex) when (ex.Number is 51010 or 51012)
            {
                FaceDetectionTiming.Outcome("NOT_IDENTIFIED");
                return NotFound(new FaceDetectionResponse { Status = "NOT_IDENTIFIED", Reason = "EMPLOYEE_NOT_FOUND" });
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError("RAG-TURNNO face-detection failed. ErrorType={ErrorType}", ex.GetType().Name);
                FaceDetectionTiming.Outcome("FAILED");
                return StatusCode(StatusCodes.Status502BadGateway, new FaceDetectionResponse { Status = "BLOCKED", Reason = "FACE_DETECTION_UNAVAILABLE" });
            }
        }

        public sealed class FaceDetectionFormRequest
        {
            [FromForm(Name = "image")]
            public IFormFile? Image { get; set; }
        }

        [HttpPost("face-detection/identify-signed")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(MaxImageBytes + 65536)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxImageBytes + 65536)]
        public async Task<IActionResult> IdentifySigned(
            [FromServices] TurnnoDeviceRequestSignatureValidator signatureValidator,
            [FromServices] FaceAccessAttemptCoordinator attempts,
            CancellationToken cancellationToken)
        {
            const string invalid = "REQUEST_INVALID";
            var attemptId = string.Empty;
            SignedFaceAccessAttempt? identity = null;
            var committing = false;
            try
            {
                if (Request.Query.Count != 0 || !Request.HasFormContentType)
                    return BadRequest(new FaceAccessResponse(attemptId, "FAILED", invalid));
                var form = await Request.ReadFormAsync(cancellationToken);
                var fields = new[] { "attemptId", "deviceId", "remainingBudgetMs" };
                if (form.Count != fields.Length || fields.Any(name => !form.TryGetValue(name, out var values) || values.Count != 1) ||
                    form.Files.Count != 1 || form.Files[0].Name != "image")
                    return BadRequest(new FaceAccessResponse(attemptId, "FAILED", invalid));
                var request = new FaceAccessSignedRequest(form["attemptId"].ToString(), form["deviceId"].ToString(),
                    form["remainingBudgetMs"].ToString(), form.Files[0]);
                attemptId = request.AttemptId;
                if (!Guid.TryParseExact(attemptId, "D", out var guid) || guid.ToString("D") != attemptId ||
                    !IsCanonicalAndroidId(request.DeviceId) ||
                    !int.TryParse(request.RemainingBudgetMs, NumberStyles.None, CultureInfo.InvariantCulture, out var budget) ||
                    budget is < 1 or > FaceAccessAttemptCoordinator.MaxBudgetMs ||
                    budget.ToString(CultureInfo.InvariantCulture) != request.RemainingBudgetMs)
                    return BadRequest(new FaceAccessResponse(attemptId, "FAILED", invalid));

                var image = await ReadSignedImageBytesAsync(request.Image, cancellationToken);
                var imageHash = ComputeHash(image.Content);
                var digest = ComputeHash(attemptId, request.DeviceId.ToLowerInvariant(), imageHash, request.RemainingBudgetMs);
                var owner = User.FindFirst("sub")?.Value ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (string.IsNullOrWhiteSpace(owner))
                    return StatusCode(StatusCodes.Status403Forbidden, new FaceAccessResponse(attemptId, "FAILED", "OWNER_REQUIRED"));
                var signature = await signatureValidator.ValidateAsync(RequestHeaders(), Request.Method, Request.Path,
                    digest, request.DeviceId, cancellationToken);
                if (!signature.IsValid) return StatusCode(StatusCodes.Status403Forbidden, new FaceAccessResponse(attemptId, "FAILED", signature.Reason));
                identity = new SignedFaceAccessAttempt(attemptId, owner, request.DeviceId, imageHash, budget);
                var admission = attempts.AdmitSigned(identity);
                if (admission.Outcome == "CONFLICT") return Conflict(new FaceAccessResponse(attemptId, "FAILED", "ATTEMPT_CONFLICT"));
                if (admission.Outcome != "NEW" && admission.Outcome != "EXISTING") return BadRequest(new FaceAccessResponse(attemptId, "FAILED", invalid));
                if (admission.Outcome == "EXISTING") return SignedResponse(admission.Attempt!);

                using var budgetCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                budgetCancellation.CancelAfter(admission.Attempt!.RemainingBudgetMs);
                var token = budgetCancellation.Token;
                if (!string.Equals(Image.DetectFormat(image.Content).Name, "JPEG", StringComparison.OrdinalIgnoreCase))
                    throw new FaceDetectionInputException("FACE_IMAGE_INVALID", "El archivo debe contener un JPEG válido.", HttpStatusCode.BadRequest);
                // Decode only for structural validation. The original signed bytes are sent unchanged.
                // TargetSize reduces output allocation; JPEG decoder internals may still use more memory.
                var validationOptions = new DecoderOptions { TargetSize = new Size(1, 1), SkipMetadata = true };
                await using (var stream = new MemoryStream(image.Content, writable: false))
                using (var decoded = await Image.LoadAsync(validationOptions, stream, token)) { }
                if (_azureFaceIdentificationService is null || _turnnoEmployeeAttendanceRepository is null)
                    throw new InvalidOperationException("Face detection services no están configurados.");
                var identification = await _azureFaceIdentificationService.IdentifyAsync(image, token);
                token.ThrowIfCancellationRequested();
                if (identification.Status != "IDENTIFIED" || !identification.EmployeeId.HasValue)
                    return SetSignedTerminal(attempts, identity, new FaceAccessResponse(attemptId, "NOT_IDENTIFIED", identification.Reason));
                var now = DateTime.UtcNow;
                var recent = await _turnnoEmployeeAttendanceRepository.GetRecentAsync(identification.EmployeeId.Value, now, token);
                token.ThrowIfCancellationRequested();
                if (recent?.IsWithinCooldown == true)
                    return SetSignedTerminal(attempts, identity, new FaceAccessResponse(attemptId, "COOLDOWN", "COOLDOWN"));
                if (!attempts.TryBeginSignedCommit(identity)) return SignedResponse(attempts.AdmitSigned(identity).Attempt!);
                committing = true;
                token.ThrowIfCancellationRequested();
                var attendance = await _turnnoEmployeeAttendanceRepository.RegisterAsync(identification.EmployeeId.Value, now,
                    request.DeviceId, (decimal?)identification.Confidence, token);
                var result = new FaceAccessResponse(attemptId, "REGISTERED", AttendanceId: attendance.AttendanceId,
                    DeviceId: attendance.DeviceId, AttendanceType: attendance.AttendanceType,
                    IdentificationConfidence: identification.Confidence, ConfidenceThreshold: identification.ConfidenceThreshold);
                return SetSignedTerminal(attempts, identity, result);
            }
            catch (FaceDetectionInputException ex)
            {
                var result = new FaceAccessResponse(attemptId, "FAILED", ex.Code);
                if (identity is not null) attempts.TrySetSignedTerminal(identity, result);
                return StatusCode((int)ex.StatusCode, result);
            }
            catch (SqlException ex) when (identity is not null && ex.Number == 51011)
            {
                return SetSignedTerminal(attempts, identity, new FaceAccessResponse(attemptId, "COOLDOWN", "COOLDOWN"));
            }
            catch (Exception ex) when (ex is SixLabors.ImageSharp.UnknownImageFormatException or SixLabors.ImageSharp.InvalidImageContentException or NotSupportedException)
            {
                var result = new FaceAccessResponse(attemptId, "FAILED", "FACE_IMAGE_INVALID");
                if (identity is not null) attempts.TrySetSignedTerminal(identity, result);
                return BadRequest(result);
            }
            catch (Exception ex) when (identity is not null)
            {
                var state = committing ? "COMMIT_UNKNOWN" : ex is OperationCanceledException ? "EXPIRED" : "FAILED";
                var reason = ex is FaceDetectionException face ? face.Code : state;
                var response = new FaceAccessResponse(attemptId, state, reason);
                attempts.TrySetSignedTerminal(identity, response);
                var current = attempts.AdmitSigned(identity).Attempt;
                if (current?.Result is not null) response = current.Result;
                var status = response.Status == "EXPIRED" ? StatusCodes.Status410Gone :
                    ex is FaceDetectionException detected ? (int)detected.StatusCode : StatusCodes.Status502BadGateway;
                return StatusCode(status, response);
            }
            catch (Exception ex) when (ex is InvalidDataException or BadHttpRequestException)
            {
                return BadRequest(new FaceAccessResponse(attemptId, "FAILED", invalid));
            }
        }

        // Hash exactly the received bytes without parsing image content before device authentication.
        private static async Task<FaceDetectionImage> ReadSignedImageBytesAsync(IFormFile file, CancellationToken cancellationToken)
        {
            if (file.Length <= 0)
                throw new FaceDetectionInputException("FACE_IMAGE_REQUIRED", "La imagen es requerida.", HttpStatusCode.BadRequest);
            if (file.Length > MaxImageBytes)
                throw new FaceDetectionInputException("FACE_IMAGE_TOO_LARGE", "La imagen excede el límite permitido.", HttpStatusCode.RequestEntityTooLarge);
            if (!string.Equals(file.ContentType, "image/jpeg", StringComparison.OrdinalIgnoreCase))
                throw new FaceDetectionInputException("FACE_IMAGE_INVALID", "La imagen debe ser JPEG.", HttpStatusCode.BadRequest);
            await using var input = file.OpenReadStream();
            using var bytes = new MemoryStream((int)file.Length);
            var buffer = new byte[81920];
            int read;
            while ((read = await input.ReadAsync(buffer, cancellationToken)) != 0)
            {
                if (bytes.Length + read > MaxImageBytes)
                    throw new FaceDetectionInputException("FACE_IMAGE_TOO_LARGE", "La imagen excede el límite permitido.", HttpStatusCode.RequestEntityTooLarge);
                bytes.Write(buffer, 0, read);
            }
            if (bytes.Length == 0)
                throw new FaceDetectionInputException("FACE_IMAGE_REQUIRED", "La imagen es requerida.", HttpStatusCode.BadRequest);
            return new FaceDetectionImage(bytes.ToArray(), "image/jpeg");
        }

        private IActionResult SetSignedTerminal(FaceAccessAttemptCoordinator attempts, SignedFaceAccessAttempt identity, FaceAccessResponse result)
        {
            if (!attempts.TrySetSignedTerminal(identity, result) && result.Status == "REGISTERED")
                attempts.TrySetSignedTerminal(identity, new FaceAccessResponse(identity.AttemptId, "COMMIT_UNKNOWN", "COMMIT_UNKNOWN"));
            var snapshot = attempts.AdmitSigned(identity).Attempt;
            return snapshot is null ? StatusCode(StatusCodes.Status410Gone, new FaceAccessResponse(identity.AttemptId, "EXPIRED")) : SignedResponse(snapshot);
        }

        private IActionResult SignedResponse(SignedFaceAccessSnapshot snapshot)
        {
            Response.Headers.CacheControl = "no-store";
            if (snapshot.State is "PROCESSING" or "COMMITTING")
                return Accepted(new FaceAccessResponse(snapshot.AttemptId, "PROCESSING"));
            if (snapshot.State == "EXPIRED") return StatusCode(StatusCodes.Status410Gone, snapshot.Result);
            if (snapshot.State == "COMMIT_UNKNOWN") return StatusCode(StatusCodes.Status504GatewayTimeout, snapshot.Result);
            return Ok(snapshot.Result);
        }

        [HttpPost("face-detection/liveness-session")]
        [Consumes("application/json")]
        [ProducesResponseType(typeof(LivenessSessionResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(FaceAccessResponse), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(FaceAccessResponse), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(FaceAccessResponse), StatusCodes.Status409Conflict)]
        [ProducesResponseType(typeof(FaceAccessResponse), StatusCodes.Status502BadGateway)]
        [ProducesResponseType(typeof(FaceAccessResponse), StatusCodes.Status504GatewayTimeout)]
        public async Task<IActionResult> CreateLivenessSession(
            [FromBody] LivenessSessionRequest request,
            [FromServices] TurnnoDeviceRequestSignatureValidator signatureValidator,
            [FromServices] FaceAccessAttemptCoordinator attempts,
            [FromServices] AzureFaceLivenessService liveness,
            CancellationToken cancellationToken)
        {
            if (!Guid.TryParse(request.AttemptId, out _) || !IsCanonicalAndroidId(request.DeviceId) || request.RemainingBudgetMs is < 1 or > FaceAccessAttemptCoordinator.MaxBudgetMs)
                return BadRequest(new FaceAccessResponse(request.AttemptId ?? string.Empty, "FAILED", "REQUEST_INVALID"));

            try
            {
                var owner = GetAttemptOwner();
                var signature = await signatureValidator.ValidateAsync(RequestHeaders(), Request.Method, Request.Path,
                    ComputeHash(request.AttemptId, request.DeviceId, request.RemainingBudgetMs.ToString(System.Globalization.CultureInfo.InvariantCulture)), request.DeviceId!, cancellationToken);
                if (!signature.IsValid)
                    return StatusCode(StatusCodes.Status403Forbidden, new FaceAccessResponse(request.AttemptId!, "FAILED", signature.Reason));

                var started = attempts.Start(new FaceAccessAttemptStart(request.AttemptId!, owner, request.DeviceId!, request.RemainingBudgetMs));
                if (started is null)
                    return Conflict(new FaceAccessResponse(request.AttemptId!, "PROCESSING", "ATTEMPT_ALREADY_EXISTS"));
                var session = await liveness.CreateSessionAsync(request.RemainingBudgetMs, cancellationToken);
                if (!attempts.TryAttachSession(request.AttemptId!, owner, request.DeviceId!, session.SessionId))
                {
                    await DeleteLivenessSessionQuietly(liveness, session.SessionId);
                    attempts.TrySetTerminal(request.AttemptId!, owner, request.DeviceId!, "FAILED",
                        new FaceAccessResponse(request.AttemptId!, "FAILED", "ATTEMPT_STATE_INVALID"));
                    return Conflict(new FaceAccessResponse(request.AttemptId!, "FAILED", "ATTEMPT_STATE_INVALID"));
                }

                Response.Headers.CacheControl = "no-store";
                return Ok(new LivenessSessionResponse(request.AttemptId!, session.SessionId, session.AuthorizationToken, request.RemainingBudgetMs, "PROCESSING"));
            }
            catch (FaceDetectionException ex)
            {
                return StatusCode((int)ex.StatusCode, new FaceAccessResponse(request.AttemptId ?? string.Empty, "FAILED", ex.Code));
            }
        }

        [HttpPost("face-detection/liveness-complete")]
        [Consumes("application/json")]
        [ProducesResponseType(typeof(FaceAccessResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(FaceAccessResponse), StatusCodes.Status202Accepted)]
        public async Task<IActionResult> CompleteLiveness(
            [FromBody] LivenessCompleteRequest request,
            [FromServices] TurnnoDeviceRequestSignatureValidator signatureValidator,
            [FromServices] FaceAccessAttemptCoordinator attempts,
            [FromServices] AzureFaceLivenessService liveness,
            CancellationToken cancellationToken)
        {
            if (!Guid.TryParse(request.AttemptId, out _) || !IsCanonicalAndroidId(request.DeviceId) || string.IsNullOrWhiteSpace(request.SessionId) || string.IsNullOrWhiteSpace(request.Digest))
                return BadRequest(new FaceAccessResponse(request.AttemptId ?? string.Empty, "FAILED", "REQUEST_INVALID"));
            var owner = GetAttemptOwner();
            var signature = await signatureValidator.ValidateAsync(RequestHeaders(), Request.Method, Request.Path,
                ComputeHash(request.AttemptId, request.DeviceId, request.SessionId, request.Digest), request.DeviceId!, cancellationToken);
            if (!signature.IsValid) return StatusCode(StatusCodes.Status403Forbidden, new FaceAccessResponse(request.AttemptId!, "FAILED", signature.Reason));
            var attempt = attempts.GetForOwner(request.AttemptId!, owner, request.DeviceId!);
            if (attempt is null) return StatusCode(StatusCodes.Status410Gone, new FaceAccessResponse(request.AttemptId!, "EXPIRED", "ATTEMPT_NOT_FOUND"));
            if (attempt.Result is not null) return Ok(attempt.Result);
            if (!string.Equals(attempt.SessionId, request.SessionId, StringComparison.Ordinal)) return StatusCode(StatusCodes.Status403Forbidden, new FaceAccessResponse(request.AttemptId!, "FAILED", "SESSION_NOT_OWNED"));

            var sessionStillProcessing = false;
            try
            {
                var result = await liveness.GetResultAsync(request.SessionId!, cancellationToken);
                if (result.IsPending)
                {
                    sessionStillProcessing = true;
                    return Accepted(new FaceAccessResponse(request.AttemptId!, "PROCESSING", Reason: result.PendingReason, RetryAfterMs: 300));
                }
                if (!string.Equals(result.Digest, request.Digest, StringComparison.Ordinal) || !result.IsRealFace || string.IsNullOrWhiteSpace(result.SessionImageId))
                    return Ok(SetTerminal(attempts, request.AttemptId!, owner, request.DeviceId!, "LIVENESS_REJECTED", "LIVENESS_REJECTED"));
                if (_azureFaceIdentificationService is null)
                    throw new InvalidOperationException("Face identification service no está configurado.");
                var identification = await _azureFaceIdentificationService.IdentifyFromSessionImageAsync(result.SessionImageId, cancellationToken);
                if (identification.Status != "IDENTIFIED" || !identification.EmployeeId.HasValue)
                    return Ok(SetTerminal(attempts, request.AttemptId!, owner, request.DeviceId!, "NOT_IDENTIFIED", identification.Reason, identification));
                if (!attempts.TryBeginCommit(request.AttemptId!, owner, request.DeviceId!))
                    return Ok(attempts.GetForOwner(request.AttemptId!, owner, request.DeviceId!)?.Result ?? new FaceAccessResponse(request.AttemptId!, "COMMIT_UNKNOWN"));
                if (_turnnoEmployeeAttendanceRepository is null)
                    throw new InvalidOperationException("Attendance repository no está configurado.");

                var now = DateTime.UtcNow;
                var recent = await _turnnoEmployeeAttendanceRepository.GetRecentAsync(identification.EmployeeId.Value, now, cancellationToken);
                if (recent?.IsWithinCooldown == true)
                    return Ok(SetTerminal(attempts, request.AttemptId!, owner, request.DeviceId!, "COOLDOWN", "COOLDOWN", identification));
                var attendance = await _turnnoEmployeeAttendanceRepository.RegisterAsync(identification.EmployeeId.Value, now, request.DeviceId!, (decimal?)identification.Confidence, cancellationToken);
                var registered = new FaceAccessResponse(request.AttemptId!, "REGISTERED", AttendanceId: attendance.AttendanceId,
                    DeviceId: attendance.DeviceId, AttendanceType: attendance.AttendanceType, IdentificationConfidence: identification.Confidence,
                    ConfidenceThreshold: identification.ConfidenceThreshold);
                attempts.TrySetTerminal(request.AttemptId!, owner, request.DeviceId!, "REGISTERED", registered);
                return Ok(registered);
            }
            catch (SqlException ex) when (ex.Number == 51011)
            {
                return Ok(SetTerminal(attempts, request.AttemptId!, owner, request.DeviceId!, "COOLDOWN", "COOLDOWN"));
            }
            catch (FaceDetectionException ex)
            {
                return StatusCode((int)ex.StatusCode, SetTerminal(attempts, request.AttemptId!, owner, request.DeviceId!, "FAILED", ex.Code));
            }
            catch (Exception ex)
            {
                _logger.LogError("RAG-TURNNO liveness complete failed. ErrorType={ErrorType}", ex.GetType().Name);
                return StatusCode(StatusCodes.Status502BadGateway, SetTerminal(attempts, request.AttemptId!, owner, request.DeviceId!, "COMMIT_UNKNOWN", "COMMIT_UNKNOWN"));
            }
            finally
            {
                if (!sessionStillProcessing)
                    await DeleteLivenessSessionQuietly(liveness, request.SessionId!);
            }
        }

        [HttpPost("face-detection/liveness-cancel")]
        [Consumes("application/json")]
        [ProducesResponseType(typeof(FaceAccessResponse), StatusCodes.Status200OK)]
        public async Task<IActionResult> CancelLiveness(
            [FromBody] LivenessCancelRequest request,
            [FromServices] TurnnoDeviceRequestSignatureValidator signatureValidator,
            [FromServices] FaceAccessAttemptCoordinator attempts,
            [FromServices] AzureFaceLivenessService liveness,
            CancellationToken cancellationToken)
        {
            if (!Guid.TryParse(request.AttemptId, out _) || !IsCanonicalAndroidId(request.DeviceId))
                return BadRequest(new FaceAccessResponse(request.AttemptId ?? string.Empty, "FAILED", "REQUEST_INVALID"));
            var owner = GetAttemptOwner();
            var signature = await signatureValidator.ValidateAsync(RequestHeaders(), Request.Method, Request.Path,
                ComputeHash(request.AttemptId, request.DeviceId), request.DeviceId!, cancellationToken);
            if (!signature.IsValid) return StatusCode(StatusCodes.Status403Forbidden, new FaceAccessResponse(request.AttemptId!, "FAILED", signature.Reason));
            var attempt = attempts.GetForOwner(request.AttemptId!, owner, request.DeviceId!);
            if (attempt is null) return StatusCode(StatusCodes.Status410Gone, new FaceAccessResponse(request.AttemptId!, "EXPIRED", "ATTEMPT_NOT_FOUND"));
            if (attempt.Result is not null) return Ok(attempt.Result);
            if (attempt.State == "COMMITTING") return Ok(new FaceAccessResponse(request.AttemptId!, "COMMIT_UNKNOWN", "COMMITTING"));
            attempts.TrySetTerminal(request.AttemptId!, owner, request.DeviceId!, "CANCELLED", new FaceAccessResponse(request.AttemptId!, "CANCELLED"));
            if (attempt.SessionId is not null) await DeleteLivenessSessionQuietly(liveness, attempt.SessionId);
            return Ok(attempts.GetForOwner(request.AttemptId!, owner, request.DeviceId!)?.Result ?? new FaceAccessResponse(request.AttemptId!, "CANCELLED"));
        }

        private FaceAccessResponse SetTerminal(FaceAccessAttemptCoordinator attempts, string attemptId, string owner, string deviceId, string state, string? reason, FaceIdentificationResult? identification = null)
        {
            var response = new FaceAccessResponse(attemptId, state, reason, IdentificationConfidence: identification?.Confidence, ConfidenceThreshold: identification?.ConfidenceThreshold);
            attempts.TrySetTerminal(attemptId, owner, deviceId, state, response);
            return attempts.GetForOwner(attemptId, owner, deviceId)?.Result ?? response;
        }

        private string GetAttemptOwner() => User.FindFirst("sub")?.Value ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? throw new InvalidOperationException("TURNNO principal sin identificador.");
        private IReadOnlyDictionary<string, string?> RequestHeaders() => Request.Headers.ToDictionary(header => header.Key, header => (string?)header.Value.ToString(), StringComparer.OrdinalIgnoreCase);
        private static bool IsCanonicalAndroidId(string? value) => value is { Length: 16 } && value.All(char.IsAsciiHexDigit);
        private static string ComputeHash(byte[] content) => Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        private static string ComputeHash(params string?[] values) => ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", values.Select(value => value?.Trim() ?? string.Empty))));
        private static async Task DeleteLivenessSessionQuietly(AzureFaceLivenessService liveness, string sessionId)
        {
            try { await liveness.DeleteSessionAsync(sessionId, CancellationToken.None); }
            catch (Exception) { /* Best effort cleanup; do not expose provider state. */ }
        }

        // Endpoint legacy de identificación: permanece separado del flujo Liveness.
        private static async Task<FaceDetectionImage> ReadFaceDetectionImageAsync(IFormFile? file, CancellationToken cancellationToken)
        {
            if (file is null || file.Length == 0)
                throw new FaceDetectionInputException("FACE_IMAGE_REQUIRED", "La imagen es requerida.", HttpStatusCode.BadRequest);
            if (file.Length > MaxImageBytes)
                throw new FaceDetectionInputException("FACE_IMAGE_TOO_LARGE", "La imagen excede el límite permitido.", HttpStatusCode.RequestEntityTooLarge);
            if (!string.Equals(file.ContentType, "image/jpeg", StringComparison.OrdinalIgnoreCase))
                throw new FaceDetectionInputException("FACE_IMAGE_INVALID", "La imagen debe ser JPEG.", HttpStatusCode.BadRequest);
            await using var input = file.OpenReadStream();
            using var bytes = new MemoryStream((int)file.Length);
            await input.CopyToAsync(bytes, cancellationToken);
            await using var validation = new MemoryStream(bytes.ToArray());
            if (await Image.IdentifyAsync(validation, cancellationToken) is null)
                throw new FaceDetectionInputException("FACE_IMAGE_INVALID", "El archivo no contiene una imagen válida.", HttpStatusCode.BadRequest);
            return new FaceDetectionImage(bytes.ToArray(), "image/jpeg");
        }

        private static FaceDetectionResponse ToFaceDetectionResponse(FaceIdentificationResult result, string? overrideStatus = null) => new()
        {
            Status = overrideStatus ?? result.Status,
            Reason = result.Reason,
            EmployeeId = result.EmployeeId,
            Confidence = result.Confidence,
            ConfidenceThreshold = result.ConfidenceThreshold
        };

        private static FaceDetectionResponse ToCooldownResponse(FaceIdentificationResult identification, RecentEmployeeAttendanceRecord attendance) => new()
        {
            Status = "COOLDOWN",
            EmployeeId = attendance.EmployeeId,
            AttendanceId = attendance.AttendanceId,
            AttendanceType = attendance.AttendanceType,
            DeviceId = attendance.DeviceId,
            AttendanceAtUtc = attendance.AttendanceAtUtc,
            Confidence = identification.Confidence,
            ConfidenceThreshold = identification.ConfidenceThreshold,
            CooldownUntilUtc = attendance.AttendanceAtUtc.AddMinutes(3)
        };

        [HttpPost("face-enrollment-service")]
        [Consumes("multipart/form-data")]
        [ProducesResponseType(typeof(FaceEnrollmentResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(FaceEnrollmentResponse), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(FaceEnrollmentResponse), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(FaceEnrollmentResponse), StatusCodes.Status409Conflict)]
        [ProducesResponseType(typeof(FaceEnrollmentResponse), StatusCodes.Status429TooManyRequests)]
        [ProducesResponseType(typeof(FaceEnrollmentResponse), StatusCodes.Status502BadGateway)]
        [ProducesResponseType(typeof(FaceEnrollmentResponse), StatusCodes.Status504GatewayTimeout)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxImageBytes * 3)]
        public async Task<IActionResult> FaceEnrollmentService(
            [FromForm] FaceEnrollmentFormRequest request,
            CancellationToken cancellationToken)
        {
            try
            {
                if (request.EmployeeId <= 0)
                {
                    throw new FaceEnrollmentValidationException(
                        "FACE_EMPLOYEE_ID_INVALID",
                        "EmployeeId debe ser mayor que cero.",
                        request.EmployeeId,
                        HttpStatusCode.BadRequest);
                }

                var images = new FaceEnrollmentImages(
                    await ReadFaceImageAsync(request.Frontal, "frontal", cancellationToken),
                    await ReadFaceImageAsync(request.Derecha, "derecha", cancellationToken),
                    await ReadFaceImageAsync(request.Izquierda, "izquierda", cancellationToken));

                if (_faceEnrollmentService is null)
                {
                    throw new InvalidOperationException("FaceEnrollmentService no está configurado.");
                }

                var response = await _faceEnrollmentService.EnrollAsync(
                    request.EmployeeId,
                    images,
                    cancellationToken);

                return Ok(response);
            }
            catch (FaceEnrollmentAlreadyCompletedException ex)
            {
                return Conflict(new FaceEnrollmentResponse
                {
                    Success = false,
                    EmployeeId = ex.EmployeeId ?? request.EmployeeId,
                    EnrollmentStatus = "ENROLLED",
                    Code = ex.Code,
                    Message = ex.Message
                });
            }
            catch (FaceEnrollmentValidationException ex)
            {
                return StatusCode((int)ex.StatusCode, new FaceEnrollmentResponse
                {
                    Success = false,
                    EmployeeId = ex.EmployeeId ?? request.EmployeeId,
                    EnrollmentStatus = "PENDING",
                    Code = ex.Code,
                    Message = ex.Message,
                    Diagnostics = ex.Diagnostics
                });
            }
            catch (FaceEnrollmentTimeoutException ex)
            {
                return StatusCode(StatusCodes.Status504GatewayTimeout, new FaceEnrollmentResponse
                {
                    Success = false,
                    EmployeeId = ex.EmployeeId ?? request.EmployeeId,
                    EnrollmentStatus = "FAILED",
                    Code = ex.Code,
                    Message = ex.Message,
                    Diagnostics = ex.Diagnostics
                });
            }
            catch (FaceEnrollmentUpstreamException ex)
            {
                if (ex.StatusCode == HttpStatusCode.TooManyRequests && ex.RetryAfterSeconds.HasValue)
                {
                    Response.Headers.RetryAfter = Math.Ceiling(ex.RetryAfterSeconds.Value).ToString(CultureInfo.InvariantCulture);
                }

                return StatusCode((int)ex.StatusCode, new FaceEnrollmentResponse
                {
                    Success = false,
                    EmployeeId = ex.EmployeeId ?? request.EmployeeId,
                    EnrollmentStatus = "FAILED",
                    Code = ex.Code,
                    Message = ex.Message,
                    Diagnostics = ex.Diagnostics
                });
            }
        }

        public sealed class FaceEnrollmentFormRequest
        {
            [FromForm(Name = "employeeId")]
            public long EmployeeId { get; set; }

            [FromForm(Name = "frontal")]
            public IFormFile? Frontal { get; set; }

            [FromForm(Name = "derecha")]
            public IFormFile? Derecha { get; set; }

            [FromForm(Name = "izquierda")]
            public IFormFile? Izquierda { get; set; }
        }

        private static async Task<FaceImage> ReadFaceImageAsync(
            IFormFile? file,
            string position,
            CancellationToken cancellationToken)
        {
            if (file is null || file.Length == 0)
            {
                throw new FaceEnrollmentValidationException(
                    "FACE_IMAGE_REQUIRED",
                    $"La fotografía {position} es requerida.",
                    null,
                    HttpStatusCode.BadRequest);
            }

            if (file.Length > MaxImageBytes || string.IsNullOrWhiteSpace(file.ContentType) || !AllowedImageContentTypes.Contains(file.ContentType))
            {
                throw new FaceEnrollmentValidationException(
                    "FACE_IMAGE_INVALID",
                    $"La fotografía {position} no tiene un formato o tamaño válido.",
                    null,
                    HttpStatusCode.BadRequest);
            }

            await using var stream = new MemoryStream((int)file.Length);
            await file.CopyToAsync(stream, cancellationToken);
            return new FaceImage(stream.ToArray(), file.ContentType);
        }

        public sealed class OcrIneFormRequest
        {
            [FromForm(Name = "tipoDocumento")]
            [System.ComponentModel.DataAnnotations.DisplayFormat(ConvertEmptyStringToNull = false)]
            [System.ComponentModel.DataAnnotations.RegularExpression("^(INE|LICENCIA_MICHOACAN_REFERENCIA|LICENCIA_GUERRERO_LA_UNION_REFERENCIA)$")]
            public string? TipoDocumento { get; set; }
            [FromForm(Name = "image")]
            public IFormFile? Image { get; set; }
        }

        private static async Task<(IActionResult? Result, MemoryStream? ImageStream)> ValidateImageAsync(
            IFormFile? image,
            CancellationToken cancellationToken)
        {
            if (image is null || image.Length == 0)
            {
                return (new BadRequestObjectResult(new { mensaje = "La imagen de la INE es requerida." }), null);
            }

            if (image.Length > MaxImageBytes)
            {
                return (new BadRequestObjectResult(new { mensaje = "La imagen de la INE no debe exceder 10 MB." }), null);
            }

            if (string.IsNullOrWhiteSpace(image.ContentType) ||
                !AllowedImageContentTypes.Contains(image.ContentType))
            {
                return (new BadRequestObjectResult(new { mensaje = "El formato de imagen no es valido." }), null);
            }

            var stream = new MemoryStream((int)image.Length);
            await image.CopyToAsync(stream, cancellationToken);
            stream.Position = 0;

            try
            {
                using var decoded = await Image.LoadAsync(stream, cancellationToken);
            }
            catch (Exception ex) when (ex is UnknownImageFormatException or InvalidImageContentException or NotSupportedException)
            {
                await stream.DisposeAsync();
                return (new BadRequestObjectResult(new { mensaje = "El archivo no contiene una imagen valida." }), null);
            }
            catch
            {
                await stream.DisposeAsync();
                throw;
            }

            stream.Position = 0;
            return (null, stream);
        }

        private static bool TryValidateRegisterEmployeeRequest(
            RegisterEmployeeRequest? request,
            out DateOnly birthDate,
            out string errorMessage)
        {
            birthDate = default;

            if (request is null)
            {
                errorMessage = "La solicitud de registro es requerida.";
                return false;
            }

            var phone = NormalizePhone(request.Telefono);
            if (phone is not null && (phone.Length != 10 || phone.Any(c => c < '0' || c > '9')))
            {
                errorMessage = "Telefono debe contener exactamente diez digitos ASCII.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(request.Nombre) ||
                string.IsNullOrWhiteSpace(request.PrimerApellido) ||
                string.IsNullOrWhiteSpace(request.Curp) ||
                string.IsNullOrWhiteSpace(request.FechaNacimiento))
            {
                errorMessage = "Nombre, primer apellido, CURP y fecha de nacimiento son requeridos.";
                return false;
            }

            var curp = request.Curp.Trim().ToUpperInvariant();
            if (!CurpRegex().IsMatch(curp))
            {
                errorMessage = "CURP debe tener 18 caracteres y formato valido.";
                return false;
            }

            if (!DateOnly.TryParseExact(
                request.FechaNacimiento.Trim(),
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out birthDate))
            {
                errorMessage = "Fecha de nacimiento debe tener formato YYYY-MM-DD.";
                return false;
            }

            if (birthDate > DateOnly.FromDateTime(DateTime.UtcNow.Date))
            {
                errorMessage = "Fecha de nacimiento no puede ser futura.";
                return false;
            }

            errorMessage = string.Empty;
            return true;
        }

        private static RegisterEmployeeRequest NormalizeRegisterEmployeeRequest(RegisterEmployeeRequest request)
        {
            return new RegisterEmployeeRequest
            {
                Nombre = request.Nombre?.Trim(),
                PrimerApellido = request.PrimerApellido?.Trim(),
                SegundoApellido = string.IsNullOrWhiteSpace(request.SegundoApellido)
                    ? null
                    : request.SegundoApellido.Trim(),
                Curp = request.Curp?.Trim().ToUpperInvariant(),
                FechaNacimiento = request.FechaNacimiento?.Trim(),
                Telefono = NormalizePhone(request.Telefono)
            };
        }

        private static string? NormalizePhone(string? phone)
        {
            if (phone is null || phone.All(c => c == ' ')) return null;
            return phone.Replace(" ", "").Replace("-", "").Replace("(", "").Replace(")", "");
        }

        private static int MapResultCodeToHttpStatus(int resultCode)
        {
            return resultCode switch
            {
                0 => StatusCodes.Status201Created,
                1 => StatusCodes.Status200OK,
                2 => StatusCodes.Status400BadRequest,
                _ => StatusCodes.Status500InternalServerError
            };
        }

        [GeneratedRegex(@"^[A-Z]{4}[0-9]{6}[HM][A-Z]{5}[A-Z0-9]{2}$", RegexOptions.Compiled)]
        private static partial Regex CurpRegex();
    }
}
