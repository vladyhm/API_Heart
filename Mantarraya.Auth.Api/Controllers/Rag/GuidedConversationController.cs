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
[Route("api/RAG-MarVirtual/guided-conversation/v1")]
[Authorize(Policy = RagMarVirtualAccessPolicy.Name)]
[ApiExplorerSettings(GroupName = "RAG-MarVirtual")]
public sealed class GuidedConversationController : ControllerBase
{
    private static readonly IReadOnlyDictionary<string, (string Command, string Prompt)> Flows =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["APPLICATION_REGISTRATION"] = ("Dar de alta una aplicación", "¿Cómo se llama la aplicación?"),
            ["COMPANY_REGISTRATION"] = ("Dar de alta una compañía", "¿Cuál es el código y el nombre de la compañía?")
        };

    private readonly ApplicationRegistrationRepository _repository;
    private readonly ILogger<GuidedConversationController> _logger;

    public GuidedConversationController(ApplicationRegistrationRepository repository, ILogger<GuidedConversationController> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    [HttpPost("open")]
    public async Task<IActionResult> Open([FromBody] GuidedConversationOpenRequest? request, CancellationToken ct)
    {
        if (Request.QueryString.HasValue) return BadRequest(new RagChatApiError("QUERY_NOT_ALLOWED", "La solicitud no admite parámetros en la URL."));
        if (request is null || request.CreationRequestId == Guid.Empty || HasExtra(request.Extra))
            return BadRequest(new RagChatApiError("INVALID_REQUEST", "La clave de apertura no es válida."));
        if (request.FlowKind is null || !Flows.TryGetValue(request.FlowKind, out var flow))
            return UnprocessableEntity(new RagChatApiError("UNSUPPORTED_FLOW", "El tipo de flujo no está habilitado."));
        if (!TryGetOperator(out var userId, out var appId)) return Unauthorized(new RagChatApiError("INVALID_SESSION", "La sesión de Faro no es válida."));
        try
        {
            var row = await _repository.OpenGuidedConversationAsync(userId, appId, request.FlowKind, request.CreationRequestId, ct);
            if (row.FlowKind != request.FlowKind) return Conflict(new RagChatApiError("CREATION_REQUEST_CONFLICT", "La solicitud ya está asociada a otro flujo."));
            return Ok(new GuidedConversationOpenResult(row.ConversationId, row.GuidedFlowId, row.FlowKind,
                row.State, row.ActiveStep, row.Revision,
                new GuidedConversationMessage(row.CommandMessageId, row.CommandText),
                new GuidedConversationMessage(row.QuestionMessageId, row.QuestionText),
                new GuidedConversationPanelState(row.ViewId, row.OperationId, row.Revision, row.ProposalState,
                    row.Name, row.Code, row.CanConfirm, row.IsCurrent), row.Replayed));
        }
        catch (SqlException ex) { return MapSqlError(ex); }
    }

    [HttpPost("cancel")]
    public async Task<IActionResult> Cancel([FromBody] GuidedConversationCancelRequest? request, CancellationToken ct)
    {
        if (Request.QueryString.HasValue) return BadRequest(new RagChatApiError("QUERY_NOT_ALLOWED", "La solicitud no admite parámetros en la URL."));
        if (request is null || request.ConversationId == Guid.Empty || request.CancelRequestId == Guid.Empty || HasExtra(request.Extra))
            return BadRequest(new RagChatApiError("INVALID_REQUEST", "La solicitud de cancelación contiene datos inválidos."));
        if (!TryGetOperator(out var userId, out var appId)) return Unauthorized(new RagChatApiError("INVALID_SESSION", "La sesión de Faro no es válida."));
        ApplicationRegistrationRepository.GuidedConversationCancelRow row;
        try
        {
            row = await _repository.CancelGuidedConversationAsync(userId, appId, request.ConversationId, request.CancelRequestId, ct);
        }
        catch (SqlException ex) when (ex.Number == 1205)
        {
            // Reconcile the durable outcome by replaying the same idempotency key exactly once.
            try
            {
                row = await _repository.CancelGuidedConversationAsync(userId, appId, request.ConversationId, request.CancelRequestId, ct);
            }
            catch (SqlException retryEx) { return MapSqlError(retryEx); }
        }
        catch (SqlException ex) { return MapSqlError(ex); }

        if (row.State == "ALREADY_COMMITTED") return Conflict(new RagChatApiError("ALREADY_COMMITTED", "El registro ya fue confirmado y no se puede cancelar."));
        return Ok(new GuidedConversationCancelResult(row.State, row.Replayed));
    }

    private IActionResult MapSqlError(SqlException ex) => ex.Number switch
    {
        51601 => StatusCode(403, new RagChatApiError("CHAT_ACCESS_REQUIRED", "La sesión ya no tiene acceso vigente al chat.")),
        51701 => BadRequest(new RagChatApiError("INVALID_REQUEST", "La solicitud contiene datos inválidos.")),
        51704 => NotFound(new RagChatApiError("FLOW_NOT_FOUND", "No se encontró un flujo cancelable para esta conversación.")),
        51706 => Conflict(new RagChatApiError("FLOW_NOT_CURRENT", "El flujo dejó de estar vigente.")),
        51708 => UnprocessableEntity(new RagChatApiError("UNSUPPORTED_FLOW", "El tipo de flujo no está habilitado.")),
        51703 or 1205 or 1222 => StatusCode(503, new RagChatApiError("RETRYABLE_CONFLICT", "No se pudo completar la acción. Reintenta con la misma clave.")),
        _ => PersistenceUnavailable(ex)
    };

    private IActionResult PersistenceUnavailable(SqlException ex)
    {
        _logger.LogError("Guided conversation lifecycle failed. SQL error {SqlErrorNumber}.", ex.Number);
        return StatusCode(503, new RagChatApiError("LIFECYCLE_UNAVAILABLE", "No se pudo completar el ciclo de vida de la conversación."));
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
