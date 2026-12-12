using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Controllers.Rag;

[ApiController]
[Route("api/RAG-MarVirtual/application-registration/v1")]
[Authorize(Policy = RagMarVirtualAccessPolicy.Name)]
[ApiExplorerSettings(GroupName = "RAG-MarVirtual")]
public sealed class RagMarVirtualApplicationRegistrationController : ControllerBase
{
    private const string NamePrompt = "¿Cómo se llama la aplicación?";
    private const string CodePrompt = "¿Cuál es el código de la aplicación?";
    private readonly ApplicationRegistrationRepository _repository;
    private readonly ILogger<RagMarVirtualApplicationRegistrationController> _logger;

    public RagMarVirtualApplicationRegistrationController(
        ApplicationRegistrationRepository repository,
        ILogger<RagMarVirtualApplicationRegistrationController> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    [HttpPost("view")]
    public async Task<IActionResult> View([FromBody] ApplicationRegistrationViewRequest? request, CancellationToken ct)
    {
        if (Request.QueryString.HasValue) return BadRequest(new RagChatApiError("QUERY_NOT_ALLOWED", "La solicitud no admite parámetros en la URL."));
        if (request is null || request.ConversationId == Guid.Empty || request.ClientViewNonce == Guid.Empty || HasExtra(request.Extra))
            return BadRequest(new RagChatApiError("INVALID_REQUEST", "La apertura contiene datos inválidos o campos no admitidos."));
        if (!TryGetOperator(out var userId, out var appId)) return Unauthorized(new RagChatApiError("INVALID_SESSION", "La sesión de Faro no es válida."));
        try
        {
            var row = await _repository.ExecuteAsync("OPEN_VIEW", userId, appId, request.ConversationId,
                request.ClientViewNonce, null, null, null, null, null, null, ct);
            return Ok(ToSnapshot(row));
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("capture")]
    public async Task<IActionResult> Capture([FromBody] ApplicationRegistrationCaptureRequest? request, CancellationToken ct)
    {
        if (Request.QueryString.HasValue) return BadRequest(new RagChatApiError("QUERY_NOT_ALLOWED", "La solicitud no admite parámetros en la URL."));
        if (request is null || !request.HasValidShape())
            return BadRequest(new RagChatApiError("INVALID_REQUEST", "La captura contiene datos inválidos o campos no admitidos."));
        if (!TryGetOperator(out var userId, out var appId)) return Unauthorized(new RagChatApiError("INVALID_SESSION", "La sesión de Faro no es válida."));
        try
        {
            var row = await _repository.ExecuteAsync("CAPTURE", userId, appId, request.ConversationId,
                null, request.ClientRequestId, request.ViewId, request.OperationId, request.Revision,
                request.Field, request.Value, ct);
            var snapshot = ToSnapshot(row);
            if (row.State == "EXPIRED") return Conflict(new ApplicationRegistrationApiError("FLOW_EXPIRED", "La propuesta venció. Inicia una nueva alta.", Snapshot: snapshot));
            var fieldError = snapshot.Errors.FirstOrDefault(error => error.Field == request.Field);
            return fieldError is null ? Ok(snapshot) : UnprocessableEntity(new ApplicationRegistrationApiError(
                fieldError.Code, fieldError.Message, fieldError.Field, snapshot));
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("status")]
    public Task<IActionResult> Status([FromBody] ApplicationRegistrationActionRequest? request, CancellationToken ct) =>
        Action("STATUS", request, ct);

    [HttpPost("confirm")]
    public Task<IActionResult> Confirm([FromBody] ApplicationRegistrationActionRequest? request, CancellationToken ct) =>
        Action("CONFIRM", request, ct);

    private async Task<IActionResult> Action(string action, ApplicationRegistrationActionRequest? request, CancellationToken ct)
    {
        if (Request.QueryString.HasValue) return BadRequest(new RagChatApiError("QUERY_NOT_ALLOWED", "La solicitud no admite parámetros en la URL."));
        var needsRevision = action == "CONFIRM";
        if (request is null || request.ConversationId == Guid.Empty || request.ViewId == Guid.Empty || request.OperationId == Guid.Empty ||
            (needsRevision && request.Revision is null or <= 0) || (!needsRevision && request.Revision is not null) || HasExtra(request.Extra))
            return BadRequest(new RagChatApiError("INVALID_REQUEST", "La acción contiene datos inválidos o campos no admitidos."));
        if (!TryGetOperator(out var userId, out var appId)) return Unauthorized(new RagChatApiError("INVALID_SESSION", "La sesión de Faro no es válida."));
        try
        {
            var row = await _repository.ExecuteAsync(action, userId, appId, request.ConversationId,
                null, null, request.ViewId, request.OperationId, request.Revision, null, null, ct);
            var snapshot = ToSnapshot(row);
            if (action == "CONFIRM" && row.State == "EXPIRED") return Conflict(new ApplicationRegistrationApiError("FLOW_EXPIRED", "La propuesta venció. Inicia una nueva alta.", Snapshot: snapshot));
            if (action == "CONFIRM" && row.CodeErrorCode == "CODE_ALREADY_EXISTS")
                return Conflict(new ApplicationRegistrationApiError("CODE_ALREADY_EXISTS",
                    "Ya existe una aplicación con ese código. Escribe otro código y vuelve a guardar.", "code", snapshot));
            return Ok(snapshot);
        }
        catch (SqlException ex) when (ex.Number is 51909 or 2601 or 2627)
        {
            try
            {
                var row = await _repository.ExecuteAsync("STATUS", userId, appId, request.ConversationId,
                    null, null, request.ViewId, request.OperationId, null, null, null, ct);
                var current = ToSnapshot(row, ("code", "CODE_ALREADY_EXISTS"));
                return Conflict(new ApplicationRegistrationApiError("CODE_ALREADY_EXISTS",
                    "Ya existe una aplicación con ese código. Escribe otro código y vuelve a guardar.", "code", current));
            }
            catch (SqlException statusError) { return MapSqlError(statusError); }
        }
        catch (SqlException ex) when (action == "CONFIRM" && (ex.Number is 51703 or 1205 or 1222))
        {
            return StatusCode(503, new RagChatApiError("OPERATION_UNKNOWN", "No se conoce el resultado del guardado. Consulta el estado antes de reintentar."));
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    private ApplicationRegistrationSnapshot ToSnapshot(
        ApplicationRegistrationRepository.ApplicationRegistrationSnapshotRow row,
        (string Field, string Code)? extraError = null)
    {
        var errors = new List<ApplicationRegistrationError>();
        AddError(errors, "name", row.NameErrorCode);
        AddError(errors, "code", row.CodeErrorCode);
        if (extraError is { } additional && errors.All(error => error.Field != additional.Field))
            AddError(errors, additional.Field, additional.Code);
        return new ApplicationRegistrationSnapshot(1, row.ConversationId, row.ViewId, row.OperationId, row.Revision,
            row.State, row.Name, row.Code, row.ResultApplicationId, errors,
            row.IsCurrent && row.State == "READY" && errors.Count == 0,
            row.IsCurrent, row.Replayed, Message(row));
    }

    private static void AddError(List<ApplicationRegistrationError> errors, string field, string? code)
    {
        if (code is null) return;
        var label = field == "name" ? "El nombre" : "El código";
        var message = code switch
        {
            "FIELD_REQUIRED" => $"{label} es obligatorio.",
            "FIELD_TOO_LONG" => field == "name" ? "El nombre admite hasta 100 unidades UTF-16." : "El código admite hasta 50 unidades UTF-16.",
            "CODE_ALREADY_EXISTS" => "El código ya existe. Escribe un código distinto.",
            _ => "Corrige este dato."
        };
        errors.Add(new ApplicationRegistrationError(field, code, message));
    }

    private static string Message(ApplicationRegistrationRepository.ApplicationRegistrationSnapshotRow row) => row.State switch
    {
        "COMMITTED" => $"Aplicación {row.Name} ({row.Code}) registrada.",
        "READY" => $"Vas a registrar {row.Name} con el código {row.Code}. ¿Confirmas el alta?",
        "CANCELLED" => "Se canceló el alta de aplicación.",
        "EXPIRED" => "La propuesta venció. Inicia una nueva alta.",
        _ when row.Name is null => NamePrompt,
        _ when row.Code is null => CodePrompt,
        _ => "Completa los datos de la aplicación."
    };

    private IActionResult MapSqlError(SqlException ex) => ex.Number switch
    {
        51701 => BadRequest(new RagChatApiError("INVALID_REQUEST", "La solicitud contiene datos inválidos.")),
        51601 => StatusCode(403, new RagChatApiError("CHAT_ACCESS_REQUIRED", "La sesión ya no tiene acceso vigente al chat.")),
        51704 => NotFound(new RagChatApiError("FLOW_NOT_FOUND", "No se encontró la propuesta solicitada.")),
        51706 => Conflict(new RagChatApiError("FLOW_NOT_CURRENT", "La propuesta dejó de ser la vigente.")),
        51708 => Conflict(new RagChatApiError("FLOW_EXPIRED", "La propuesta venció. Inicia una nueva alta.")),
        51707 => Conflict(new RagChatApiError("REVISION_CONFLICT", "Los datos cambiaron. Revisa el resumen vigente.")),
        51703 or 1205 or 1222 => StatusCode(503, new RagChatApiError("RETRYABLE_CONFLICT", "No se pudo completar la operación. Reintenta la misma acción.")),
        _ => PersistenceUnavailable(ex)
    };

    private IActionResult PersistenceUnavailable(SqlException ex)
    {
        _logger.LogError("Application registration persistence failed. SQL error {SqlErrorNumber}.", ex.Number);
        return StatusCode(503, new RagChatApiError("PERSISTENCE_UNAVAILABLE", "No se obtuvo respuesta del guardado. Consulta el estado o reintenta la misma acción."));
    }

    private bool TryGetOperator(out Guid userId, out Guid applicationId)
    {
        var id = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        userId = Guid.Empty;
        applicationId = Guid.Empty;
        return Guid.TryParse(id, out userId) && Guid.TryParse(User.FindFirst("applicationId")?.Value, out applicationId);
    }

    private static bool HasExtra(Dictionary<string, System.Text.Json.JsonElement>? extra) => extra is { Count: > 0 };
}
