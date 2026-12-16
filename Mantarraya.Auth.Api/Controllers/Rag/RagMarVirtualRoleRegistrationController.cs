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
[Route("api/RAG-MarVirtual/role-registration/v1")]
[Authorize(Policy = RagMarVirtualAccessPolicy.Name)]
[ApiExplorerSettings(GroupName = "RAG-MarVirtual")]
public sealed class RagMarVirtualRoleRegistrationController : ControllerBase
{
    private readonly RoleRegistrationRepository _repository;
    private readonly ILogger<RagMarVirtualRoleRegistrationController> _logger;

    public RagMarVirtualRoleRegistrationController(RoleRegistrationRepository repository, ILogger<RagMarVirtualRoleRegistrationController> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    [HttpPost("open")]
    public async Task<IActionResult> Open([FromBody] RoleRegistrationOpenRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var appId)) return InvalidSession();
        try
        {
            var row = await _repository.OpenAsync(userId, appId, request.CreationRequestId, ct);
            return row is null ? Unavailable() : Ok(ToSnapshot(row));
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("view")]
    public async Task<IActionResult> View([FromBody] RoleRegistrationViewRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var appId)) return InvalidSession();
        try
        {
            var row = await _repository.ViewAsync(userId, appId, request, ct);
            return row is null ? NotFound(NotFoundError()) : SnapshotResult(row);
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("capture")]
    public async Task<IActionResult> Capture([FromBody] RoleRegistrationCaptureRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var appId)) return InvalidSession();
        try
        {
            var row = await _repository.CaptureAsync(userId, appId, request, ct);
            return row is null ? NotFound(NotFoundError()) : SnapshotResult(row);
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("confirm")]
    public async Task<IActionResult> Confirm([FromBody] RoleRegistrationActionRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var appId)) return InvalidSession();
        try
        {
            var row = await _repository.ConfirmAsync(userId, appId, request, ct);
            return row is null ? NotFound(NotFoundError()) : SnapshotResult(row);
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("status")]
    public async Task<IActionResult> Status([FromBody] RoleRegistrationStatusRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var appId)) return InvalidSession();
        try
        {
            var row = await _repository.StatusAsync(userId, appId, request, ct);
            return row is null ? NotFound(NotFoundError()) : SnapshotResult(row);
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("cancel")]
    public async Task<IActionResult> Cancel([FromBody] RoleRegistrationCancelRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var appId)) return InvalidSession();
        try
        {
            var row = await _repository.CancelAsync(userId, appId, request, ct);
            return row is null ? NotFound(NotFoundError()) : SnapshotResult(row);
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    private IActionResult SnapshotResult(RoleRegistrationRepository.RoleRegistrationOperationRow row)
    {
        var snapshot = ToSnapshot(row);
        return row.Status switch
        {
            "EXPIRED" => Conflict(new RoleRegistrationApiError("FLOW_EXPIRED", snapshot.Message, Snapshot: snapshot)),
            "CANCELLED" or "COMMITTED" => Ok(snapshot),
            _ => Ok(snapshot)
        };
    }

    private static RoleRegistrationSnapshot ToSnapshot(RoleRegistrationRepository.RoleRegistrationOperationRow row)
    {
        var message = row.Status switch
        {
            "COMMITTED" => string.IsNullOrWhiteSpace(row.Name) ? "Rol registrado." : $"Rol {row.Name} registrado.",
            "CANCELLED" => "Se canceló el alta del rol.",
            "EXPIRED" => "La captura venció. Inicia una nueva alta.",
            _ => row.CurrentStep switch
            {
                "APPLICATION" => "¿En qué aplicación?",
                "NAME" => "¿Cuál es el nombre del rol?",
                "DESCRIPTION" => "¿Qué descripción tendrá? (Opcional)",
                "REVIEW" => "Revisa la aplicación y los datos antes de Guardar.",
                _ => "Completa los datos del rol."
            }
        };
        return new RoleRegistrationSnapshot(1, row.ConversationId, row.ViewId, row.OperationId, row.Revision,
            row.Status, row.CurrentStep, row.TargetApplicationId, row.Name, row.Description, row.ResultRoleId,
            row.ExpiresAtUtc, row.Status == "PENDING" && row.CurrentStep == "REVIEW", message);
    }

    private IActionResult MapSqlError(SqlException ex) => ex.Number switch
    {
        51601 => StatusCode(403, new RoleRegistrationApiError("FARO_ADMIN_REQUIRED", "Esta función requiere una sesión administrativa de Faro vigente.")),
        51101 => BadRequest(new RoleRegistrationApiError("INVALID_REQUEST", "La solicitud contiene datos inválidos.")),
        51102 => BadRequest(new RoleRegistrationApiError("FIELD_TOO_LONG", "El valor excede la longitud permitida.")),
        51104 => NotFound(NotFoundError()),
        51105 => Conflict(new RoleRegistrationApiError("CAPTURE_ORDER_INVALID", "Revisa el paso de captura antes de continuar.")),
        51106 => NotFound(new RoleRegistrationApiError("APPLICATION_NOT_ELIGIBLE", "La aplicación seleccionada no está disponible.")),
        51107 => Conflict(new RoleRegistrationApiError("REVISION_CONFLICT", "Los datos cambiaron. Consulta el resumen vigente.")),
        51108 => Conflict(new RoleRegistrationApiError("OPERATION_TERMINAL", "La operación ya terminó y no admite cambios.")),
        51109 => Conflict(new RoleRegistrationApiError("ROLE_ALREADY_EXISTS", "Ya existe un rol con ese nombre en la aplicación seleccionada.", "name")),
        51122 or 1205 or 1222 => StatusCode(503, new RoleRegistrationApiError("OPERATION_UNKNOWN", "No se conoce el resultado. Consulta el estado de la misma operación antes de reintentar.")),
        _ => PersistenceUnavailable(ex)
    };

    private IActionResult PersistenceUnavailable(SqlException ex)
    {
        _logger.LogError("Role registration persistence failed. SQL error {SqlErrorNumber}.", ex.Number);
        return StatusCode(503, new RoleRegistrationApiError("PERSISTENCE_UNAVAILABLE", "No se pudo completar la operación de rol."));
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
    private IActionResult QueryNotAllowed() => BadRequest(new RoleRegistrationApiError("QUERY_NOT_ALLOWED", "La solicitud no admite parámetros en la URL."));
    private IActionResult InvalidRequest() => BadRequest(new RoleRegistrationApiError("INVALID_REQUEST", "La solicitud contiene datos inválidos o campos no admitidos."));
    private IActionResult InvalidSession() => Unauthorized(new RoleRegistrationApiError("INVALID_SESSION", "La sesión de Faro no es válida."));
    private static RoleRegistrationApiError NotFoundError() => new("NOT_FOUND", "No se encontró una operación accesible.");
    private IActionResult Unavailable() => StatusCode(503, new RoleRegistrationApiError("PERSISTENCE_UNAVAILABLE", "No se pudo abrir la operación de rol."));
}
