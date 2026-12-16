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
[Route("api/RAG-MarVirtual/company-application-link/v1")]
[Authorize(Policy = RagMarVirtualAccessPolicy.Name)]
[ApiExplorerSettings(GroupName = "RAG-MarVirtual")]
public sealed class RagMarVirtualCompanyApplicationLinkController : ControllerBase
{
    private readonly CompanyApplicationLinkRepository _repository;
    private readonly ILogger<RagMarVirtualCompanyApplicationLinkController> _logger;

    public RagMarVirtualCompanyApplicationLinkController(CompanyApplicationLinkRepository repository,
        ILogger<RagMarVirtualCompanyApplicationLinkController> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    [HttpPost("companies/search")]
    public async Task<IActionResult> SearchCompanies([FromBody] CompanyApplicationEntitySearchRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator()) return InvalidSession();
        try { return Ok(new CompanyApplicationLinkSearchResponse<CompanyApplicationLinkSearchItem>(await _repository.SearchCompaniesAsync(request.Query, ct))); }
        catch (SqlException ex) { return PersistenceUnavailable(ex); }
    }

    [HttpPost("applications/search")]
    public async Task<IActionResult> SearchApplications([FromBody] CompanyApplicationEntitySearchRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator()) return InvalidSession();
        try { return Ok(new CompanyApplicationLinkSearchResponse<CompanyApplicationLinkApplicationItem>(await _repository.SearchApplicationsAsync(request.Query, ct))); }
        catch (SqlException ex) { return PersistenceUnavailable(ex); }
    }

    [HttpPost("status")]
    public async Task<IActionResult> Status([FromBody] CompanyApplicationLinkRequest? request, CancellationToken ct)
    {
        if (HasQuery()) return QueryNotAllowed();
        if (request is null || !request.HasValidShape()) return InvalidRequest();
        if (!TryGetOperator()) return InvalidSession();
        try
        {
            var result = await _repository.StatusAsync(request, ct);
            return result is null ? NotFound(new CompanyApplicationLinkError("NOT_FOUND", "No se encontró el estado del vínculo.")) : Ok(result);
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("save")]
    public async Task<IActionResult> Save([FromBody] CompanyApplicationLinkRequest? request, CancellationToken ct)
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
                "ALREADY_ACTIVE" => Ok(result),
                "INACTIVE" => Conflict(new CompanyApplicationLinkError("LINK_INACTIVE", "El vínculo existe, pero está inactivo. No se reactivó.")),
                _ => PersistenceUnavailable(null)
            };
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            // The table's composite PK is the final concurrency guard. Read its exact pair after a race.
            try
            {
                var current = await _repository.StatusAsync(request, ct);
                if (current?.State == "ACTIVE") return Ok(new CompanyApplicationLinkSnapshot("ALREADY_ACTIVE", request.CompanyId, request.ApplicationId));
                if (current?.State == "INACTIVE") return Conflict(new CompanyApplicationLinkError("LINK_INACTIVE", "El vínculo existe, pero está inactivo. No se reactivó."));
            }
            catch (SqlException statusError) { return PersistenceUnavailable(statusError); }
            return PersistenceUnavailable(ex);
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    private IActionResult MapSqlError(SqlException ex) => ex.Number switch
    {
        51301 => NotFound(new CompanyApplicationLinkError("ENTITY_NOT_ELIGIBLE", "La compañía y la aplicación deben existir y estar activas.")),
        51302 => InvalidRequest(),
        1205 or 1222 => StatusCode(StatusCodes.Status503ServiceUnavailable,
            new CompanyApplicationLinkError("OPERATION_UNKNOWN", "No se conoce el resultado. Consulta el estado del mismo vínculo antes de reintentar.")),
        _ => PersistenceUnavailable(ex)
    };

    private IActionResult PersistenceUnavailable(SqlException? ex)
    {
        if (ex is not null) _logger.LogError("Company application link persistence failed. SQL error {SqlErrorNumber}.", ex.Number);
        return StatusCode(StatusCodes.Status503ServiceUnavailable,
            new CompanyApplicationLinkError("PERSISTENCE_UNAVAILABLE", "No se pudo completar la operación del vínculo."));
    }

    private bool TryGetOperator()
    {
        var id = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(id, out _) &&
            Guid.TryParse(User.FindFirst("applicationId")?.Value, out _) &&
            string.Equals(User.FindFirst("applicationCode")?.Value, "ELFARO", StringComparison.Ordinal);
    }

    private bool HasQuery() => Request.QueryString.HasValue;
    private IActionResult QueryNotAllowed() => BadRequest(new CompanyApplicationLinkError("QUERY_NOT_ALLOWED", "La solicitud no admite parámetros en la URL."));
    private IActionResult InvalidRequest() => BadRequest(new CompanyApplicationLinkError("INVALID_REQUEST", "La solicitud contiene datos inválidos o campos no admitidos."));
    private IActionResult InvalidSession() => Unauthorized(new CompanyApplicationLinkError("INVALID_SESSION", "La sesión de Faro no es válida."));
}
