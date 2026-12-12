using System.Globalization;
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
[Route("api/RAG-MarVirtual/screen-registration/v1")]
[Authorize(Policy = RagMarVirtualAccessPolicy.Name)]
[ApiExplorerSettings(GroupName = "RAG-MarVirtual")]
public sealed class RagMarVirtualScreenRegistrationController : ControllerBase
{
    private readonly ScreenRegistrationRepository _repository;
    private readonly ILogger<RagMarVirtualScreenRegistrationController> _logger;

    public RagMarVirtualScreenRegistrationController(
        ScreenRegistrationRepository repository,
        ILogger<RagMarVirtualScreenRegistrationController> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    [HttpPost("open")]
    public async Task<IActionResult> Open([FromBody] ScreenRegistrationOpenRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var sessionApplicationId)) return InvalidSession();
        try
        {
            var row = await _repository.OpenAsync(userId, sessionApplicationId, request.CreationRequestId, ct);
            return row is null ? Unavailable() : Ok(ToSnapshot(row));
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("view")]
    public async Task<IActionResult> View([FromBody] ScreenRegistrationViewRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var sessionApplicationId)) return InvalidSession();
        try
        {
            var row = await _repository.ViewAsync(userId, sessionApplicationId, request, ct);
            return row is null ? NotFound(NotFoundError()) : SnapshotResult(row);
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("capture")]
    public async Task<IActionResult> Capture([FromBody] ScreenRegistrationCaptureRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is { Field: "CODE" })
        {
            if (string.IsNullOrWhiteSpace(request.Value))
                return BadRequest(new ScreenRegistrationApiError("FIELD_REQUIRED", "El código es obligatorio.", "code"));
            if (request.Value.Trim().Length > 80)
                return BadRequest(new ScreenRegistrationApiError("FIELD_TOO_LONG", "El código no puede exceder 80 caracteres.", "code"));
        }
        if (request is { Field: "ROUTE" })
        {
            if (string.IsNullOrWhiteSpace(request.Value))
                return BadRequest(new ScreenRegistrationApiError("FIELD_REQUIRED", "La ruta es obligatoria.", "route"));
            if (request.Value.Trim().Length > 200)
                return BadRequest(new ScreenRegistrationApiError("FIELD_TOO_LONG", "La ruta no puede exceder 200 caracteres.", "route"));
        }
        if (request is { Field: "TITLE", Value: { Length: > 120 } })
            return BadRequest(new ScreenRegistrationApiError("FIELD_TOO_LONG", "El título no puede exceder 120 caracteres.", "title"));
        if (request is { Field: "SORT_ORDER" } && !int.TryParse(request.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            return BadRequest(new ScreenRegistrationApiError("FIELD_INVALID", "El orden debe ser un número entero.", "sortOrder"));
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var sessionApplicationId)) return InvalidSession();
        try
        {
            var row = await _repository.CaptureAsync(userId, sessionApplicationId, request, ct);
            return row is null ? NotFound(NotFoundError()) : SnapshotResult(row);
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("confirm")]
    public async Task<IActionResult> Confirm([FromBody] ScreenRegistrationActionRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var sessionApplicationId)) return InvalidSession();
        try
        {
            var row = await _repository.ConfirmAsync(userId, sessionApplicationId, request, ct);
            return row is null ? NotFound(NotFoundError()) : SnapshotResult(row);
        }
        catch (SqlException ex) when (ex.Number == 51809)
        {
            try
            {
                var view = new ScreenRegistrationViewRequest(request.ConversationId, request.ViewId, request.OperationId);
                var row = await _repository.ViewAsync(userId, sessionApplicationId, view, ct);
                var snapshot = row is null ? null : ToSnapshot(row, "CODE_ALREADY_EXISTS");
                return Conflict(new ScreenRegistrationApiError(
                    "CODE_ALREADY_EXISTS", "Ya existe una pantalla con ese código en la aplicación seleccionada.", "code", snapshot));
            }
            catch (SqlException statusError) { return MapSqlError(statusError); }
        }
        catch (SqlException ex) { return MapSqlError(ex, "CONFIRM"); }
    }

    [HttpPost("status")]
    public async Task<IActionResult> Status([FromBody] ScreenRegistrationStatusRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var sessionApplicationId)) return InvalidSession();
        try
        {
            var row = await _repository.StatusAsync(userId, sessionApplicationId, request, ct);
            return row is null ? NotFound(NotFoundError()) : SnapshotResult(row);
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("cancel")]
    public async Task<IActionResult> Cancel([FromBody] ScreenRegistrationCancelRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var sessionApplicationId)) return InvalidSession();
        try
        {
            var row = await _repository.CancelAsync(userId, sessionApplicationId, request, ct);
            return row is null ? NotFound(NotFoundError()) : SnapshotResult(row);
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    private IActionResult SnapshotResult(ScreenRegistrationRepository.ScreenRegistrationOperationRow row)
    {
        var snapshot = ToSnapshot(row);
        return row.Status switch
        {
            "EXPIRED" => Conflict(new ScreenRegistrationApiError("FLOW_EXPIRED", snapshot.Message, Snapshot: snapshot)),
            "CANCELLED" => Ok(snapshot),
            "COMMITTED" => Ok(snapshot),
            _ => Ok(snapshot)
        };
    }

    private static ScreenRegistrationSnapshot ToSnapshot(
        ScreenRegistrationRepository.ScreenRegistrationOperationRow row, string? error = null)
    {
        var step = row.CurrentStep;
        var message = error switch
        {
            "CODE_ALREADY_EXISTS" => "Ya existe una pantalla con ese código. Corrige el código para continuar.",
            _ => row.Status switch
            {
                "COMMITTED" => string.IsNullOrWhiteSpace(row.Code) ? "Pantalla registrada." : $"Pantalla {row.Code} registrada.",
                "CANCELLED" => "Se canceló el alta de pantalla.",
                "EXPIRED" => "La propuesta venció. Inicia una nueva alta.",
                _ => step switch
                {
                    "APPLICATION" => "¿En qué aplicación?",
                    "CODE" => "¿Cuál es el código de la pantalla?",
                    "ROUTE" => "¿Cuál es la ruta?",
                    "TITLE_OPTIONAL" => "¿Qué título tendrá? (Opcional)",
                    "SORT_ORDER_OPTIONAL" => "¿Qué orden tendrá? (Opcional)",
                    "REVIEW" => "Revisa la aplicación y los datos antes de Guardar.",
                    _ => "Completa los datos de la pantalla."
                }
            }
        };
        return new ScreenRegistrationSnapshot(1, row.ConversationId, row.ViewId, row.OperationId,
            row.Revision, row.Status, step, row.TargetApplicationId, row.Code, row.Route, row.Title,
            row.SortOrder, row.ResultScreenId,
            row.Status == "PENDING" && step == "REVIEW" && error is null, message);
    }

    private IActionResult MapSqlError(SqlException ex, string? action = null) => ex.Number switch
    {
        51801 => BadRequest(new ScreenRegistrationApiError("INVALID_REQUEST", "La solicitud contiene datos inválidos.")),
        51804 => NotFound(NotFoundError()),
        51807 => Conflict(new ScreenRegistrationApiError("REVISION_CONFLICT", "Los datos cambiaron. Revisa el resumen vigente.")),
        51808 => Conflict(new ScreenRegistrationApiError("OPERATION_TERMINAL", "La operación ya terminó y no admite cambios.")),
        51809 => Conflict(new ScreenRegistrationApiError("CODE_ALREADY_EXISTS", "Ya existe una pantalla con ese código.", "code")),
        1205 or 1222 when action == "CONFIRM" => StatusCode(503, new ScreenRegistrationApiError("OPERATION_UNKNOWN", "No se conoce el resultado del guardado. Consulta el estado antes de reintentar.")),
        1205 or 1222 => StatusCode(503, new ScreenRegistrationApiError("RETRYABLE_CONFLICT", "No se pudo completar la acción. Reintenta la misma operación.")),
        _ => PersistenceUnavailable(ex)
    };

    private IActionResult PersistenceUnavailable(SqlException ex)
    {
        _logger.LogError("Screen registration persistence failed. SQL error {SqlErrorNumber}.", ex.Number);
        return StatusCode(503, new ScreenRegistrationApiError("PERSISTENCE_UNAVAILABLE", "No se pudo completar la operación de pantalla."));
    }

    private bool TryGetOperator(out Guid userId, out Guid sessionApplicationId)
    {
        var id = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        userId = Guid.Empty;
        sessionApplicationId = Guid.Empty;
        return string.Equals(User.FindFirst("applicationCode")?.Value, "ELFARO", StringComparison.Ordinal)
            && Guid.TryParse(id, out userId)
            && Guid.TryParse(User.FindFirst("applicationId")?.Value, out sessionApplicationId);
    }

    private bool HasQuery() => Request.QueryString.HasValue;
    private IActionResult QueryNotAllowed() => BadRequest(new ScreenRegistrationApiError("QUERY_NOT_ALLOWED", "La solicitud no admite parámetros en la URL."));
    private IActionResult InvalidRequest() => BadRequest(new ScreenRegistrationApiError("INVALID_REQUEST", "La solicitud contiene datos inválidos o campos no admitidos."));
    private IActionResult InvalidSession() => Unauthorized(new ScreenRegistrationApiError("INVALID_SESSION", "La sesión de Faro no es válida."));
    private static ScreenRegistrationApiError NotFoundError() => new("NOT_FOUND", "No se encontró una operación accesible.");
    private IActionResult Unavailable() => StatusCode(503, new ScreenRegistrationApiError("PERSISTENCE_UNAVAILABLE", "No se pudo abrir la operación de pantalla."));
}
