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
[Route("api/RAG-MarVirtual/role-screen-link/v1")]
[Authorize(Policy = RagMarVirtualAccessPolicy.Name)]
[ApiExplorerSettings(GroupName = "RAG-MarVirtual")]
public sealed class RagMarVirtualRoleScreenLinkController : ControllerBase
{
    private readonly RoleScreenLinkRepository _repository;
    private readonly ILogger<RagMarVirtualRoleScreenLinkController> _logger;

    public RagMarVirtualRoleScreenLinkController(RoleScreenLinkRepository repository,
        ILogger<RagMarVirtualRoleScreenLinkController> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    [HttpPost("roles/search")]
    public async Task<IActionResult> SearchRoles([FromBody] RoleScreenLinkRoleSearchRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator()) return InvalidSession();
        try { return Ok(new RoleScreenLinkSearchResponse<RoleScreenLinkRoleOption>(await _repository.SearchRolesAsync(request.Query, request.ScreenId, request.RoleId, ct))); }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("screens/search")]
    public async Task<IActionResult> SearchScreens([FromBody] RoleScreenLinkScreenSearchRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator()) return InvalidSession();
        try { return Ok(new RoleScreenLinkSearchResponse<RoleScreenLinkScreenOption>(await _repository.SearchScreensAsync(request.Query, request.RoleId, request.ScreenId, ct))); }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("status")]
    public async Task<IActionResult> Status([FromBody] RoleScreenLinkRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator()) return InvalidSession();
        try
        {
            var result = await _repository.StatusAsync(request, ct);
            return result is null ? PersistenceUnavailable(null) : Ok(result);
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("save")]
    public async Task<IActionResult> Save([FromBody] RoleScreenLinkRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator()) return InvalidSession();
        try
        {
            var result = await _repository.SaveAsync(request, ct);
            if (result is null) return PersistenceUnavailable(null);
            return result.State switch
            {
                "CREATED" => StatusCode(StatusCodes.Status201Created, result),
                "ALREADY_LINKED" => Ok(result),
                _ => PersistenceUnavailable(null)
            };
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627 or 1205 or 1222)
        {
            // Resolve a duplicate race/uncertain transaction only for this exact pair.
            try
            {
                var current = await _repository.StatusAsync(request, ct);
                if (current?.State == "LINKED")
                    return Ok(new RoleScreenLinkSnapshot("ALREADY_LINKED", request.RoleId, request.ScreenId, current.ApplicationId));
                if (ex.Number is 1205 or 1222) return OperationUnknown();
            }
            catch (SqlException statusError) { return PersistenceUnavailable(statusError); }
            return MapSqlError(ex);
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    private IActionResult MapSqlError(SqlException ex) => ex.Number switch
    {
        51301 => NotFound(new RoleScreenLinkError("ENTITY_NOT_ELIGIBLE", "El rol y la pantalla deben existir en la misma aplicación activa; la pantalla debe estar activa.")),
        51302 => InvalidRequest(),
        1205 or 1222 => OperationUnknown(),
        _ => PersistenceUnavailable(ex)
    };

    private IActionResult PersistenceUnavailable(SqlException? ex)
    {
        if (ex is not null) _logger.LogError("Role screen link persistence failed. SQL error {SqlErrorNumber}.", ex.Number);
        return StatusCode(StatusCodes.Status503ServiceUnavailable,
            new RoleScreenLinkError("PERSISTENCE_UNAVAILABLE", "No se pudo completar la operación del vínculo."));
    }

    private IActionResult OperationUnknown() => StatusCode(StatusCodes.Status503ServiceUnavailable,
        new RoleScreenLinkError("OPERATION_UNKNOWN", "No se conoce el resultado. Consulta el estado de la misma pareja antes de reintentar."));

    private bool TryGetOperator()
    {
        var id = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(id, out _) &&
            Guid.TryParse(User.FindFirst("applicationId")?.Value, out _) &&
            string.Equals(User.FindFirst("applicationCode")?.Value, "ELFARO", StringComparison.Ordinal);
    }

    private bool HasQuery() => Request.QueryString.HasValue;
    private IActionResult QueryNotAllowed() => BadRequest(new RoleScreenLinkError("QUERY_NOT_ALLOWED", "La solicitud no admite parámetros en la URL."));
    private IActionResult InvalidRequest() => BadRequest(new RoleScreenLinkError("INVALID_REQUEST", "La solicitud contiene datos inválidos o campos no admitidos."));
    private IActionResult InvalidSession() => Unauthorized(new RoleScreenLinkError("INVALID_SESSION", "La sesión de Faro no es válida."));
}
