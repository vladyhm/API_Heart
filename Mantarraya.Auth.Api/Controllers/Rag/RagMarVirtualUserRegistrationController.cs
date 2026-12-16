using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Controllers.Rag;

[ApiController]
[Route("api/RAG-MarVirtual/user-registration/v1")]
[Authorize(Policy = RagMarVirtualAccessPolicy.Name)]
[ApiExplorerSettings(GroupName = "RAG-MarVirtual")]
public sealed class RagMarVirtualUserRegistrationController(
    UserRegistrationRepository repository,
    PasswordHasher passwordHasher,
    ILogger<RagMarVirtualUserRegistrationController> logger) : ControllerBase
{
    [HttpPost("open")]
    public async Task<IActionResult> Open(UserRegistrationOpenRequest? request, CancellationToken ct)
    {
        if (HasQuery() || request is null || request.CreationRequestId == Guid.Empty) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var appId)) return InvalidSession();
        try { return SnapshotResult(await repository.OpenAsync(userId, appId, request.CreationRequestId, ct)); }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("capture")]
    public async Task<IActionResult> Capture(UserRegistrationCaptureRequest? request, CancellationToken ct)
    {
        if (HasQuery() || request is null || !UserRegistrationRequestValidator.ValidOperation(request.OperationId, request.ConversationId, request.ViewId, request.Revision)
            || request.Field is not ("EMAIL" or "NAME" or "PHONE" or "APPLICATION" or "ROLE")) return InvalidRequest();
        if (request.Field == "EMAIL" && (request.Value?.Length > 256 || !UserRegistrationRequestValidator.ValidEmail(request.Value?.Trim())))
            return BadRequest(new UserRegistrationApiError("INVALID_EMAIL", "Escribe un correo válido de hasta 256 caracteres."));
        if (request.Value?.Length > 256) return InvalidRequest();
        if (request.Field == "NAME" && (string.IsNullOrWhiteSpace(request.Value) || request.Value.Length > 150))
            return BadRequest(new UserRegistrationApiError("INVALID_NAME", "El nombre es obligatorio y admite hasta 150 caracteres."));
        if (request.Field == "PHONE" && request.Value?.Length > 30)
            return BadRequest(new UserRegistrationApiError("PHONE_TOO_LONG", "El teléfono admite hasta 30 caracteres."));
        if (!TryGetOperator(out var userId, out var appId)) return InvalidSession();
        try { return SnapshotResult(await repository.CaptureAsync(userId, appId, request, ct)); }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("roles")]
    public async Task<IActionResult> Roles(UserRegistrationRoleSearchRequest? request, CancellationToken ct)
    {
        if (HasQuery() || request is null || request.ApplicationId == Guid.Empty) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var appId)) return InvalidSession();
        try { return Ok(new UserRegistrationList<UserRegistrationRole>(await repository.RolesAsync(userId, appId, request.ApplicationId, ct))); }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("view")]
    public async Task<IActionResult> View(UserRegistrationActionRequest? request, CancellationToken ct)
    {
        if (HasQuery() || !Valid(request)) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var appId)) return InvalidSession();
        try { return SnapshotResult(await repository.ViewAsync(userId, appId, request!, ct)); }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("confirm")]
    public async Task<IActionResult> Confirm(UserRegistrationConfirmRequest? request, CancellationToken ct)
    {
        if (HasQuery() || request is null || !UserRegistrationRequestValidator.ValidOperation(request.OperationId, request.ConversationId, request.ViewId, request.Revision)) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var appId)) return InvalidSession();
        byte[]? hash = null;
        byte[]? salt = null;
        string? password = request.Password;
        request.Password = null;
        try
        {
            var current = await repository.ViewAsync(userId, appId, new UserRegistrationActionRequest
            {
                OperationId = request.OperationId, ConversationId = request.ConversationId,
                ViewId = request.ViewId, Revision = request.Revision
            }, ct);
            if (current is null) return NotFound(new UserRegistrationApiError("NOT_FOUND", "No se encontró una captura accesible."));
            if (current.Status is "COMMITTED" or "CANCELLED" or "EXPIRED") return SnapshotResult(current);
            if (!current.CanConfirm) return Conflict(new UserRegistrationApiError("CAPTURE_INCOMPLETE", "Completa los datos y revisa el resumen antes de Guardar.", Snapshot(current)));
            if (current.ExistingUser != true)
            {
                if (string.IsNullOrEmpty(password) || password.Length < 8)
                    return BadRequest(new UserRegistrationApiError("PASSWORD_INVALID", "La contraseña debe tener al menos 8 caracteres."));
                var generated = passwordHasher.HashPassword(password);
                hash = generated.hash;
                salt = generated.salt;
            }
            else if (!string.IsNullOrEmpty(password)) return BadRequest(new UserRegistrationApiError("PASSWORD_NOT_ALLOWED", "No se solicita contraseña para una cuenta existente."));
            password = null;
            return SnapshotResult(await repository.ConfirmAsync(userId, appId, request, hash, salt, ct));
        }
        catch (SqlException ex) { return MapSqlError(ex); }
        finally
        {
            password = null;
            request.Password = null;
            if (hash is not null) CryptographicOperations.ZeroMemory(hash);
            if (salt is not null) CryptographicOperations.ZeroMemory(salt);
        }
    }

    [HttpPost("status")]
    public async Task<IActionResult> Status(UserRegistrationStatusRequest? request, CancellationToken ct)
    {
        if (HasQuery() || request is null || request.OperationId == Guid.Empty) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var appId)) return InvalidSession();
        try { return SnapshotResult(await repository.StatusAsync(userId, appId, request.OperationId, ct)); }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("cancel")]
    public async Task<IActionResult> Cancel(UserRegistrationActionRequest? request, CancellationToken ct)
    {
        if (HasQuery() || !Valid(request)) return InvalidRequest();
        if (!TryGetOperator(out var userId, out var appId)) return InvalidSession();
        try { return SnapshotResult(await repository.CancelAsync(userId, appId, request!, ct)); }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    private IActionResult SnapshotResult(UserRegistrationRepository.UserRegistrationOperationRow? row)
    {
        if (row is null) return NotFound(new UserRegistrationApiError("NOT_FOUND", "No se encontró una captura accesible."));
        var snapshot = Snapshot(row);
        return row.Status == "EXPIRED" ? Conflict(new UserRegistrationApiError("FLOW_EXPIRED", snapshot.Message, snapshot)) : Ok(snapshot);
    }

    private static UserRegistrationSnapshot Snapshot(UserRegistrationRepository.UserRegistrationOperationRow row)
    {
        IReadOnlyList<UserRegistrationScreen> screens = [];
        if (!string.IsNullOrWhiteSpace(row.ScreensJson))
            screens = JsonSerializer.Deserialize<List<UserRegistrationScreen>>(row.ScreensJson) ?? [];
        var message = row.Status switch
        {
            "COMMITTED" => "Usuario registrado y acceso concedido.",
            "CANCELLED" => "Se canceló el alta del usuario.",
            "EXPIRED" => "La captura venció. Inicia una nueva alta.",
            _ => row.CurrentStep switch
            {
                "EMAIL" => "¿Cuál es el correo del usuario?",
                "NAME" => "¿Cuál es el nombre de la cuenta nueva?",
                "PHONE" => "¿Cuál es el teléfono?",
                "APPLICATION" => "¿A qué aplicación tendrá acceso?",
                "ROLE" => "¿Qué rol debe asignarse?",
                "REVIEW" => "Revisa los datos y el acceso antes de Guardar.",
                _ => "Completa los datos del usuario."
            }
        };
        return new UserRegistrationSnapshot(1, row.ConversationId, row.ViewId, row.OperationId, row.Revision,
            row.Status, row.CurrentStep, row.Email, row.ExistingUser, row.TargetApplicationId, row.ApplicationName,
            row.ApplicationCode, row.TargetRoleId, row.RoleName, row.Name, row.Phone, screens, row.ResultUserId,
            row.ExpiresAtUtc, row.CanConfirm, message);
    }

    private IActionResult MapSqlError(SqlException ex) => ex.Number switch
    {
        51601 => StatusCode(403, new UserRegistrationApiError("FARO_ADMIN_REQUIRED", "La operación requiere administración vigente de Faro.")),
        51201 => BadRequest(new UserRegistrationApiError("INVALID_REQUEST", "La solicitud contiene datos inválidos.")),
        51202 => BadRequest(new UserRegistrationApiError("FIELD_TOO_LONG", "El dato excede el límite permitido.")),
        51203 => Conflict(new UserRegistrationApiError("USERNAME_CONFLICT", "El correo ya está asociado a otro nombre de usuario; corrígelo o cancela.")),
        51204 => Conflict(new UserRegistrationApiError("ACCOUNT_UNAVAILABLE", "La cuenta existente no es elegible para recibir acceso.")),
        51205 => NotFound(new UserRegistrationApiError("APPLICATION_NOT_ELIGIBLE", "La aplicación no está activa o disponible.")),
        51206 => NotFound(new UserRegistrationApiError("ROLE_NOT_ELIGIBLE", "El rol no tiene pantallas activas disponibles en esa aplicación.")),
        51207 => Conflict(new UserRegistrationApiError("MEMBERSHIP_INACTIVE", "La membresía existente está inactiva y no se modificó.")),
        51208 => Conflict(new UserRegistrationApiError("REVISION_CONFLICT", "Los datos cambiaron; consulta el resumen vigente.")),
        51209 => Conflict(new UserRegistrationApiError("OPERATION_TERMINAL", "La operación ya terminó y no admite cambios.")),
        51210 => Conflict(new UserRegistrationApiError("CAPTURE_ORDER_INVALID", "El paso de captura no coincide con el estado actual.")),
        51212 => Conflict(new UserRegistrationApiError("EMAIL_CONFLICT", "El correo cambió de estado durante la captura. Inicia otra vez para resolverlo.")),
        51213 => BadRequest(new UserRegistrationApiError("USERNAME_TOO_LONG", "El correo excede el máximo de 100 caracteres permitido para el nombre de usuario.")),
        51211 or 1205 or 1222 => StatusCode(503, new UserRegistrationApiError("OPERATION_UNKNOWN", "No se conoce el resultado; consulta el estado de esta operación antes de reintentar.")),
        _ => PersistenceUnavailable(ex)
    };

    private IActionResult PersistenceUnavailable(SqlException ex)
    {
        logger.LogError("User registration persistence failed. SQL error {SqlErrorNumber}.", ex.Number);
        return StatusCode(503, new UserRegistrationApiError("PERSISTENCE_UNAVAILABLE", "No se pudo completar el alta del usuario."));
    }

    private bool TryGetOperator(out Guid userId, out Guid sessionAppId)
    {
        var id = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        userId = Guid.Empty; sessionAppId = Guid.Empty;
        return RagMarVirtualAccessPolicy.Allows(User) && Guid.TryParse(id, out userId)
            && Guid.TryParse(User.FindFirst("applicationId")?.Value, out sessionAppId);
    }

    private static bool Valid(UserRegistrationActionRequest? request) => request is not null
        && UserRegistrationRequestValidator.ValidOperation(request.OperationId, request.ConversationId, request.ViewId, request.Revision);
    private bool HasQuery() => Request.QueryString.HasValue;
    private IActionResult InvalidRequest() => BadRequest(new UserRegistrationApiError("INVALID_REQUEST", "La solicitud contiene datos inválidos o campos no admitidos."));
    private IActionResult InvalidSession() => Unauthorized(new UserRegistrationApiError("INVALID_SESSION", "La sesión Faro no es válida."));
}
