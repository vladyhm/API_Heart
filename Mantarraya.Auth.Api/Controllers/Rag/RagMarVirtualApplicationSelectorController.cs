using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Controllers.Rag;

[ApiController]
[Route("api/RAG-MarVirtual/application-selector/v1")]
[Authorize(Policy = RagMarVirtualAccessPolicy.Name)]
[ApiExplorerSettings(GroupName = "RAG-MarVirtual")]
public sealed class RagMarVirtualApplicationSelectorController : ControllerBase
{
    private readonly ScreenRegistrationRepository _repository;
    private readonly ILogger<RagMarVirtualApplicationSelectorController> _logger;

    public RagMarVirtualApplicationSelectorController(
        ScreenRegistrationRepository repository,
        ILogger<RagMarVirtualApplicationSelectorController> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    [HttpPost("search")]
    public async Task<IActionResult> Search([FromBody] ScreenApplicationSearchRequest? request, CancellationToken ct)
    {
        if (request is null || !request.HasValidShape())
            return BadRequest(new ScreenRegistrationApiError("INVALID_REQUEST", "La búsqueda contiene datos inválidos."));
        if (!RagMarVirtualAccessPolicy.Allows(User))
            return StatusCode(StatusCodes.Status403Forbidden,
                new ScreenRegistrationApiError("SCREEN_REGISTRATION_NOT_ALLOWED", "La operación no está permitida."));
        try
        {
            var items = await _repository.SearchActiveApplicationsAsync(request.Query.Trim(), ct);
            return Ok(new ScreenApplicationSearchResponse(items));
        }
        catch (SqlException ex)
        {
            _logger.LogWarning("Application selector unavailable ({Number}).", ex.Number);
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new ScreenRegistrationApiError("PERSISTENCE_UNAVAILABLE", "No fue posible buscar aplicaciones."));
        }
    }
}
