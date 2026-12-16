using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Controllers.Rag;

[ApiController]
[Route("api/RAG-MarVirtual")]
[Authorize(Policy = RagMarVirtualAccessPolicy.Name)]
[ApiExplorerSettings(GroupName = "RAG-MarVirtual")]
public sealed partial class RagMarVirtualController : ControllerBase
{
    private readonly RagMarVirtualRepository _repository;
    private readonly ScreenRegistrationRepository? _applicationSelector;
    private readonly IRagChatIntentClassifier _classifier;
    private readonly ILogger<RagMarVirtualController> _logger;

    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public RagMarVirtualController(RagMarVirtualRepository repository, ScreenRegistrationRepository applicationSelector, IRagChatIntentClassifier classifier, ILogger<RagMarVirtualController> logger)
    {
        _repository = repository; _applicationSelector = applicationSelector; _classifier = classifier; _logger = logger;
    }

    public RagMarVirtualController(RagMarVirtualRepository repository, IRagChatIntentClassifier classifier, ILogger<RagMarVirtualController> logger)
    {
        _repository = repository; _classifier = classifier; _logger = logger;
    }

    [HttpPost("chat")]
    [ProducesResponseType(typeof(RagChatResponse),StatusCodes.Status200OK)]
    public async Task<IActionResult> Chat([FromBody] RagChatRequest? request,CancellationToken ct)
    {
        if(Request.QueryString.HasValue)return BadRequest(new RagChatApiError("QUERY_NOT_ALLOWED","La consulta debe enviarse en el cuerpo de la solicitud."));
        var rawQuestion = request?.Question;
        var question = request?.CompanyRegistration is null ? rawQuestion?.Trim() : rawQuestion;
        if(string.IsNullOrWhiteSpace(question)||question.Length>2000)return BadRequest(new RagChatApiError("INVALID_REQUEST","Escribe una consulta de hasta 2000 caracteres."));
        if(!TryGetOperator(out var userId,out var appId))return Unauthorized(new RagChatApiError("INVALID_SESSION","La sesión de Faro no es válida. Inicia sesión nuevamente."));
        try
        {
            await _repository.AssertFaroAdminAsync(userId,appId,ct);
            HttpContext.Items[FoundryRagChatIntentClassifier.AuthorizedCounterKey] = 0;
            Response.Headers["X-Faro-Agent-Calls"] = "0";
            if (request!.CompanyRegistration is not null || string.Equals(question, "Dar de alta una compañía", StringComparison.Ordinal))
                return await ProcessCompanyRegistrationChat(request, question, userId, appId, ct);
            RagChatConversationDetail? prior=null; RagChatContext? context=null;
            if(request!.ConversationId is Guid id){prior=await _repository.GetConversationAsync(userId,appId,id,ct);if(prior is null)return NotFound(new RagChatApiError("CONVERSATION_NOT_FOUND","No se encontró la conversación solicitada."));context=await _repository.GetContextAsync(userId,appId,id,ct);}
            if (context is { RelationCode: "NONE" } &&
                prior?.Messages.LastOrDefault() is { Role: "assistant", Intent: "clarify" } &&
                IsBareContextContinuation(question))
            {
                var relationClarification = new RagChatIntent("query", null, null, null)
                {
                    RelationCode = "NONE", NeedsClarification = true
                };
                return await SaveAnswer(userId, appId, request.ConversationId, question,
                    Clarification(relationClarification), "clarify", relationClarification, ct);
            }
            if (context is null && prior is not null && IsBareContextContinuation(question) &&
                prior.Messages.LastOrDefault() is { Role: "assistant", Intent: not null } expiredPrevious &&
                IsContextualAssistantIntent(expiredPrevious.Intent))
            {
                return await SaveAnswer(userId, appId, request.ConversationId, question,
                    "El contexto de la consulta anterior caducó. Vuelve a seleccionar la entidad o escribe de nuevo la consulta completa.",
                    "clarify", null, ct);
            }
            if (context is { RelationCode: "APPLICATION_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: not null } &&
                context.ExpiresAtUtc > DateTime.UtcNow &&
                prior?.Messages.LastOrDefault() is { Role: "assistant", Intent: "clarify" } previous &&
                previous.Content.StartsWith(AccountClarificationHeading, StringComparison.Ordinal) &&
                System.Text.RegularExpressions.Regex.IsMatch(question, @"^[\p{L}\p{N}][\p{L}\p{N}._@+-]{0,99}$"))
            {
                var pending = new RagChatIntent("query", null, context.SubjectQuery, null)
                {
                    RelationCode = "APPLICATION_USER",
                    DirectionCode = "RIGHT_TO_LEFT",
                    ApplicationQuery = context.ApplicationQuery
                };
                if (ExplicitEmail.IsMatch(question))
                {
                    var resolved = pending with { SubjectQuery = question };
                    var emailMatches = await _repository.ExploreAsync(userId, appId, resolved, ct);
                    if (emailMatches.Count > 0)
                    {
                        var result = ProjectAnswer(resolved, emailMatches);
                        return await SaveAnswer(userId, appId, request.ConversationId, question,
                            PresentationText(result), resolved.RelationCode, resolved, ct, result);
                    }
                    return await SaveAnswer(userId, appId, request.ConversationId, question,
                        "No encontré registros activos que coincidan con esa consulta.", resolved.RelationCode, resolved, ct);
                }                var choices = await _repository.ExploreAsync(userId, appId, pending, ct);
                var selected = choices.Where(row => string.Equals(row.LeftCode, question, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (selected.Length > 0)
                {
                    var resolved = pending with { SubjectQuery = question };
                    var result = ProjectAnswer(resolved, selected);
                    return await SaveAnswer(userId, appId, request.ConversationId, question,
                        PresentationText(result), resolved.RelationCode, resolved, ct, result);
                }
            }
            if (context is { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: not null } &&
                context.ExpiresAtUtc > DateTime.UtcNow &&
                prior?.Messages.LastOrDefault() is { Role: "assistant", Intent: "clarify" } roleClarification &&
                roleClarification.Content.StartsWith(AccountClarificationHeading, StringComparison.Ordinal) &&
                Regex.IsMatch(question, @"^[\p{L}\p{N}][\p{L}\p{N}._@+-]{0,99}$"))
            {
                var pendingRole = new RagChatIntent("query", null, context.SubjectQuery, null)
                {
                    RelationCode = "ROLE_USER", DirectionCode = "RIGHT_TO_LEFT",
                    ApplicationQuery = context.ApplicationQuery,
                    SourceEntityType = RagChatEntityType.USER, OutputEntityType = RagChatEntityType.ROLE
                };
                if (ExplicitEmail.IsMatch(question))
                {
                    var resolved = pendingRole with { SubjectQuery = question };
                    var emailMatches = await _repository.ExploreAsync(userId, appId, resolved, ct);
                    if (emailMatches.Count > 0)
                    {
                        var result = ProjectAnswer(resolved, emailMatches);
                        return await SaveAnswer(userId, appId, request.ConversationId, question,
                            PresentationText(result), resolved.RelationCode, resolved, ct, result);
                    }
                    return await SaveAnswer(userId, appId, request.ConversationId, question,
                        "No encontré registros activos que coincidan con esa consulta.", resolved.RelationCode, resolved, ct);
                }                var choices = await _repository.ExploreAsync(userId, appId, pendingRole, ct);
                var selected = choices.Where(row => string.Equals(row.LeftCode, question, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (selected.Length > 0)
                {
                    var resolved = pendingRole with { SubjectQuery = question };
                    var result = ProjectAnswer(resolved, selected);
                    return await SaveAnswer(userId, appId, request.ConversationId, question,
                        PresentationText(result), resolved.RelationCode, resolved, ct, result);
                }
            }
            if (context is { RelationCode: "USER_EMAIL" or "USER_PHONE", DirectionCode: "LEFT_TO_RIGHT", SubjectQuery: not null } &&
                context.ExpiresAtUtc > DateTime.UtcNow &&
                prior?.Messages.LastOrDefault() is { Role: "assistant", Intent: "clarify" } contactClarification &&
                contactClarification.Content.StartsWith(AccountClarificationHeading, StringComparison.Ordinal) &&
                Regex.IsMatch(question, @"^[\p{L}\p{N}][\p{L}\p{N}._@+-]{0,99}$"))
            {
                var pendingContact = new RagChatIntent("query", null, context.SubjectQuery, null)
                {
                    RelationCode = context.RelationCode,
                    DirectionCode = "LEFT_TO_RIGHT"
                };
                var choices = await _repository.ExploreAsync(userId, appId, pendingContact, ct);
                var selected = choices.Where(row => string.Equals(row.LeftCode, question, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (selected.Length > 0)
                {
                    var resolved = pendingContact with { SubjectQuery = question };
                    var result = ProjectAnswer(resolved, selected);
                    return await SaveAnswer(userId, appId, request.ConversationId, question,
                        PresentationText(result), resolved.RelationCode, resolved, ct, result);
                }
            }

            var intent = ResolveDeterministicIntent(question, context);

            if (intent is not null && HasIncompleteExplicitUserIdentifier(question, intent)) intent = null;
            string effectiveQuestion = question;
            var acceptedAgentCatalogRetry = false;
            if (intent is null)
            {
                if (!_classifier.IsConfigured) return StatusCode(503, new RagChatApiError("FARO_CHAT_NOT_CONFIGURED", "Faro Chat no configurado."));
                var agent = FoundryRagChatIntentClassifier.Validate(await _classifier.ClassifyAsync(question, ct));
                // Solo valores enum/fijos; jamás la reformulación o el mensaje del agente.
                Response.Headers["X-Faro-Agent-Action"] = agent.Accion;
                Response.Headers["X-Faro-Catalog-Retry"] = "NOT_REQUESTED";
                if (agent.Accion != "reintentar")
                    return await SaveAnswer(userId, appId, request.ConversationId, question, SafeAgentMessage(agent.MensajeAlUsuario, question),
                        agent.Accion == "fuera_de_alcance" ? "out_of_scope" : "clarify", null, ct);
                effectiveQuestion = agent.ConsultaReformulada!;
                intent = ResolveDeterministicIntent(effectiveQuestion, context);
                if (intent is not null) intent = NormalizeNamedUserLookup(effectiveQuestion, intent);
                if (intent is not null) intent = NormalizeRoleUserLookup(effectiveQuestion, intent);
                if (intent is not null) intent = RestoreExplicitRoleUserFilters(question, effectiveQuestion, intent);
                if (intent is not null) intent = NormalizeEntityListing(effectiveQuestion, intent);
                Response.Headers["X-Faro-Catalog-Retry"] = "NO_MATCH";
                if (intent is null || intent.Intent != "query" || intent.NeedsClarification || intent.RelationCode == "NONE")
                    return await SaveAnswer(userId, appId, request.ConversationId, question, SafeAgentMessage(agent.MensajeAlUsuario, question), "clarify", null, ct);
                if (HasIncompleteExplicitUserIdentifier(effectiveQuestion, intent) || !PreservesAgentIdentifiers(question, effectiveQuestion, intent))
                {
                    Response.Headers["X-Faro-Catalog-Retry"] = "FILTER_REJECTED";
                    return await SaveAnswer(userId, appId, request.ConversationId, question, SafeAgentMessage(agent.MensajeAlUsuario, question), "clarify", null, ct);
                }
                if (!PreservesNamedUserLookupTerm(question, effectiveQuestion, intent))
                {
                    Response.Headers["X-Faro-Catalog-Retry"] = "FILTER_REJECTED";
                    return await SaveAnswer(userId, appId, request.ConversationId, question,
                        SafeAgentMessage(agent.MensajeAlUsuario, question), "clarify", null, ct);
                }
                // El agente no puede ampliar los filtros de un seguimiento vigente.
                var contextual = TryFollowUp(question, context) ?? TryResolveCurrentContextQuestion(question, context);
                if (contextual is not null && !TryPreserveContextualFilters(intent, contextual, out intent))
                {
                    Response.Headers["X-Faro-Catalog-Retry"] = "FILTER_REJECTED";
                    return await SaveAnswer(userId, appId, request.ConversationId, question, SafeAgentMessage(agent.MensajeAlUsuario, question), "clarify", null, ct);
                }
                Response.Headers["X-Faro-Catalog-Retry"] = "AUTHORIZATION_PENDING";
                await _repository.AssertFaroAdminAsync(userId, appId, ct);
                Response.Headers["X-Faro-Catalog-Retry"] = "ACCEPTED";
                acceptedAgentCatalogRetry = true;
                // Preserve the already validated agent message for the single catalog retry.
                // If the authorized query returns no rows, the no-match path can surface it
                // after applying its safety checks instead of losing it to a generic fallback.
                intent = intent with { NoMatchText = SafeAgentMessage(agent.MensajeAlUsuario, question) };
            }
            else
            {
                intent = NormalizeNamedUserLookup(question, intent);
                intent = NormalizeRoleUserLookup(question, intent);
                intent = NormalizeEntityListing(question, intent);
            }
            intent = await RefineImplicitRoleSourceAsync(question, intent,
                (entityType, token) => _repository.ListEntitiesAsync(userId, appId, entityType, token), ct);
            if (intent.Intent == "query" && intent.RelationCode == "USER_VISIBLE_SCREENS" &&
                string.IsNullOrWhiteSpace(intent.SubjectQuery))
            {
                intent = intent with { NeedsClarification = true };
            }
            if(intent.Intent=="out_of_scope")return await SaveAnswer(userId,appId,request.ConversationId,question,"Puedo consultar las seis relaciones de acceso en modo de solo lectura. No puedo cambiar permisos ni atender solicitudes fuera de ese alcance.","out_of_scope",null,ct);
            if(intent.RelationCode=="NONE"||intent.NeedsClarification)return await SaveAnswer(userId,appId,request.ConversationId,question,Clarification(intent),"clarify",intent,ct);
            if (intent.CatalogEntityType is { } catalogType && intent.ListEntityOnly)
            {
                var catalogRows = await _repository.ListEntitiesAsync(userId, appId, catalogType, ct);
                catalogRows = FilterCatalogRows(intent, catalogRows);
                var catalogIntent = WithRequestedDetails(intent, question);
                var catalogUserEmails = catalogType == RagChatEntityType.USER
                    ? await FindEmailByUserNameAsync(userId, appId, catalogIntent, catalogRows, ct)
                    : null;
                var catalogPresentation = ProjectAnswerWithUserEmailMap(catalogIntent, catalogRows, catalogUserEmails);
                return await SaveAnswer(userId, appId, request.ConversationId, question,
                    PresentationText(catalogPresentation), ResponseIntentForCatalog(intent), intent, ct, catalogPresentation);
            }
            intent = WithRequestedDetails(intent, question);
            var rows = intent.RelationCode == "ROLE_DESCRIPTION"
                ? await ListRoleDescriptionsAsync(userId, appId, intent, ct)
                : acceptedAgentCatalogRetry
                    ? await ExecuteSingleAcceptedCatalogRetryAsync(() => _repository.ExploreAsync(userId, appId, intent, ct))
                    : await _repository.ExploreAsync(userId, appId, intent, ct);
            if (rows.Count == 0 && !acceptedAgentCatalogRetry && TryGetNameSearchTokens(intent, out var nameTokens))
            {
                var tokenMatches = new List<IReadOnlyList<RagExplorerRow>>(nameTokens.Length);
                foreach (var token in nameTokens)
                {
                    var tokenIntent = intent with { SubjectQuery = token };
                    var matches = await _repository.ExploreAsync(userId, appId, tokenIntent, ct);
                    if (matches.Count == 0) break;
                    tokenMatches.Add(matches);
                }

                if (tokenMatches.Count == nameTokens.Length)
                {
                    var matchingUsers = tokenMatches
                        .Skip(1)
                        .Select(matches => matches.Select(row => UserResultIdentity(row, intent)).ToHashSet(StringComparer.OrdinalIgnoreCase))
                        .Aggregate(tokenMatches[0].Select(row => UserResultIdentity(row, intent)).ToHashSet(StringComparer.OrdinalIgnoreCase),
                            (intersection, matches) => { intersection.IntersectWith(matches); return intersection; });
                    rows = tokenMatches[0].Where(row => matchingUsers.Contains(UserResultIdentity(row, intent))).ToArray();
                }
            }

            // A role lookup can return no rows even though the subject name maps
            // to multiple active accounts in the requested application (for
            // example, homonyms whose accounts currently have no roles there).
            // Resolve ambiguity from the authorized application-user relation;
            // keep the pending ROLE_USER intent so selecting an account retries
            // the original role query with that exact username.
            if (rows.Count == 0 && intent is { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT", SourceEntityType: RagChatEntityType.USER,
                    SubjectQuery: not null, ApplicationQuery: not null })
            {
                // Chat_ExploreAccess only permits APPLICATION_USER/LEFT_TO_RIGHT
                // for a subject search; its explicit application filter is rejected
                // for this relation. Search the authorized relationship by subject,
                // then enforce the requested application before presenting anything.
                var userLookup = BuildRoleHomonymLookup(intent);
                var lookupRows = await _repository.ExploreAsync(userId, appId, userLookup, ct);
                var matchingUsers = FilterRoleHomonymLookupToApplication(lookupRows, intent.ApplicationQuery);
                var clarification = await TryBuildRoleHomonymClarificationAsync(userId, appId, intent, matchingUsers, ct);
                if (clarification is not null)
                    return await SaveAnswer(userId, appId, request.ConversationId, question,
                        PresentationText(clarification), "clarify", intent, ct, clarification);
            }

            var originValidation = ValidateExplicitOrigin(intent, rows);
            if (originValidation.Clarification is not null)
            {
                if (ShouldBuildSelectableUserHomonymClarification(intent, originValidation.Rows))
                {
                    var selectableUsers = await BuildUserHomonymClarificationAsync(userId, appId, intent, originValidation.Rows, ct);
                    if (selectableUsers.SelectableContent?.Items?.SelectMany(item => item)
                        .Any(fragment => fragment.Entity?.EntityType == RagChatEntityType.USER) == true)
                        return await SaveAnswer(userId, appId, request.ConversationId, question,
                            PresentationText(selectableUsers), "clarify", intent, ct, selectableUsers);
                }
                return await SaveAnswer(userId, appId, request.ConversationId, question,
                    originValidation.Clarification, "clarify", intent, ct);
            }
            rows = originValidation.Rows;

            if (rows.Count == 0)
            {
                string noMatch;
                if (intent is { RelationCode: "APPLICATION_SCREEN", ApplicationQuery: not null } && _applicationSelector is not null)
                {
                    var activeApplications = await _applicationSelector.SearchActiveApplicationsAsync(intent.ApplicationQuery, ct);
                    noMatch = ApplicationScreenNoMatchText(intent, activeApplications);
                }
                else
                {
                    noMatch = IsSafeNoMatch(intent.NoMatchText, question)
                        ? intent.NoMatchText!.Trim()
                        : "No encontré registros activos que coincidan con esa consulta.";
                }
                return await SaveAnswer(userId, appId, request.ConversationId, question, noMatch,
                    intent.RelationCode, intent, ct);
            }
            rows = PreferExactUserName(intent, rows);
            var homonyms=FindHomonyms(intent,rows);
            if (homonyms is not null)
            {
                var homonymPresentation = await BuildUserHomonymClarificationAsync(userId, appId, intent, rows, ct);
                return await SaveAnswer(userId, appId, request.ConversationId, question,
                    homonyms, "clarify", intent, ct, homonymPresentation);
            }
            var userEmailByName = await FindEmailByUserNameAsync(userId, appId, intent, rows, ct);
            var presentation = userEmailByName is null
                ? ProjectAnswer(intent, rows)
                : ProjectAnswerWithUserEmailMap(intent, rows, userEmailByName);
            return await SaveAnswer(userId,appId,request.ConversationId,question, PresentationText(presentation), intent.RelationCode, intent, ct, presentation);
        }
        catch(SqlException ex) when(ex.Number==51601)
        {
            if (Response.Headers["X-Faro-Catalog-Retry"] == "AUTHORIZATION_PENDING") Response.Headers["X-Faro-Catalog-Retry"] = "AUTHORIZATION_REJECTED";
            return StatusCode(403,new RagChatApiError("FARO_ADMIN_REQUIRED","Esta función requiere una sesión administrativa de Faro vigente."));
        }
        catch(SqlException ex){_logger.LogError("RAG-MarVirtual SQL operation failed. SQL error number {SqlErrorNumber}.",ex.Number);return StatusCode(503,new RagChatApiError("ACCESS_DATA_UNAVAILABLE","No fue posible consultar los accesos en este momento."));}
        catch(RagChatProviderException ex) when(ex.Code=="FARO_CHAT_NOT_CONFIGURED"){return StatusCode(503,new RagChatApiError("FARO_CHAT_NOT_CONFIGURED","Faro Chat no configurado."));}
        catch(RagChatProviderException ex) when(ex.StatusCode==429){_logger.LogWarning("RAG-MarVirtual Foundry rate limit reached. Error code {ErrorCode}.",ex.Code);return StatusCode(429,new RagChatApiError(ex.Code,"El asistente alcanzó el límite de consultas. Inténtalo más tarde."));}
        catch(RagChatProviderException ex){_logger.LogWarning("RAG-MarVirtual Foundry request failed. Error code {ErrorCode}.",ex.Code);return StatusCode(503,new RagChatApiError(ex.Code,"El asistente no está disponible en este momento."));}
        catch(JsonException){_logger.LogWarning("RAG-MarVirtual Foundry returned invalid structured intent.");return StatusCode(502,new RagChatApiError("INVALID_MODEL_OUTPUT","No se pudo validar la intención de la consulta."));}
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){return StatusCode(504,new RagChatApiError("FOUNDRY_TIMEOUT","La consulta tardó demasiado. Inténtalo nuevamente."));}
    }

    [HttpPost("context/clear")]
    public async Task<IActionResult> ClearContext(CancellationToken ct){if(Request.QueryString.HasValue)return BadRequest(new RagChatApiError("QUERY_NOT_ALLOWED","La solicitud no admite parámetros en la URL."));if(!TryGetOperator(out var userId,out var appId))return Unauthorized(new RagChatApiError("INVALID_SESSION","La sesión de Faro no es válida."));try{await _repository.ClearContextAsync(userId,appId,ct);return NoContent();}catch(SqlException ex) when(ex.Number==51601){return StatusCode(403,new RagChatApiError("FARO_ADMIN_REQUIRED","Esta función requiere una sesión administrativa de Faro vigente."));}catch(SqlException ex){_logger.LogError("RAG-MarVirtual context clear failed. SQL error {SqlErrorNumber}.",ex.Number);return StatusCode(503,new RagChatApiError("CHAT_CONTEXT_UNAVAILABLE","No fue posible limpiar el contexto."));}}

    [HttpPost("conversations/list")]
    public async Task<IActionResult> ListConversations([FromBody] RagChatListRequest? request,CancellationToken ct){if(Request.QueryString.HasValue)return BadRequest(new RagChatApiError("QUERY_NOT_ALLOWED","La solicitud no admite parámetros en la URL."));if(!TryGetOperator(out var userId,out var appId))return Unauthorized(new RagChatApiError("INVALID_SESSION","La sesión de Faro no es válida."));try{await _repository.AssertFaroAdminAsync(userId,appId,ct);return Ok(await _repository.ListConversationsAsync(userId,appId,ct));}catch(SqlException ex) when(ex.Number==51601){return StatusCode(403,new RagChatApiError("FARO_ADMIN_REQUIRED","Esta función requiere una sesión administrativa de Faro vigente."));}catch(SqlException ex){_logger.LogError("RAG-MarVirtual conversation list failed. SQL error {SqlErrorNumber}.",ex.Number);return StatusCode(503,new RagChatApiError("CHAT_HISTORY_UNAVAILABLE","No fue posible consultar el historial."));}}

    [HttpGet("catalog/summary")]
    [ProducesResponseType(typeof(RagCatalogSummary), StatusCodes.Status200OK)]
    public async Task<IActionResult> CatalogSummary(CancellationToken ct)
    {
        if (Request.QueryString.HasValue)
            return BadRequest(new RagChatApiError("QUERY_NOT_ALLOWED", "La solicitud no admite parámetros en la URL."));
        if (!TryGetOperator(out var userId, out var appId))
            return Unauthorized(new RagChatApiError("INVALID_SESSION", "La sesión de Faro no es válida."));
        try
        {
            await _repository.AssertFaroAdminAsync(userId, appId, ct);
            var entityTypes = new[]
            {
                RagChatEntityType.APPLICATION, RagChatEntityType.SCREEN,
                RagChatEntityType.ROLE, RagChatEntityType.USER, RagChatEntityType.DEVICE
            };
            var catalogs = await Task.WhenAll(entityTypes.Select(type => _repository.ListEntitiesAsync(userId, appId, type, ct)));
            return Ok(new RagCatalogSummary(catalogs[0].Count, catalogs[1].Count, catalogs[2].Count,
                catalogs[3].Count, catalogs[4].Count));
        }
        catch (SqlException ex) when (ex.Number == 51601)
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                new RagChatApiError("FARO_ADMIN_REQUIRED", "Esta función requiere una sesión administrativa de Faro vigente."));
        }
        catch (SqlException ex)
        {
            _logger.LogError("RAG-MarVirtual catalog summary failed. SQL error {SqlErrorNumber}.", ex.Number);
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new RagChatApiError("CATALOG_UNAVAILABLE", "No fue posible consultar el resumen del catálogo."));
        }
    }

    [HttpPost("conversations/open")]
    public async Task<IActionResult> OpenConversation([FromBody] RagChatOpenRequest? request,CancellationToken ct){if(Request.QueryString.HasValue)return BadRequest(new RagChatApiError("QUERY_NOT_ALLOWED","La solicitud no admite parámetros en la URL."));if(request is null||request.ConversationId==Guid.Empty)return BadRequest(new RagChatApiError("INVALID_REQUEST","Selecciona una conversación válida."));if(!TryGetOperator(out var userId,out var appId))return Unauthorized(new RagChatApiError("INVALID_SESSION","La sesión de Faro no es válida."));try{await _repository.AssertFaroAdminAsync(userId,appId,ct);var result=await _repository.GetConversationAsync(userId,appId,request.ConversationId,ct);return result is null?NotFound(new RagChatApiError("CONVERSATION_NOT_FOUND","No se encontró la conversación solicitada.")):Ok(result);}catch(SqlException ex) when(ex.Number==51601){return StatusCode(403,new RagChatApiError("FARO_ADMIN_REQUIRED","Esta función requiere una sesión administrativa de Faro vigente."));}catch(SqlException ex){_logger.LogError("RAG-MarVirtual conversation open failed. SQL error {SqlErrorNumber}.",ex.Number);return StatusCode(503,new RagChatApiError("CHAT_HISTORY_UNAVAILABLE","No fue posible abrir la conversación."));}}
    private static RagChatIntent? ResolveDeterministicIntent(string question, RagChatContext? context)
    {
        var intent =
        TryResolveInsertedUserRoleApplicationDraft(question)
        ?? TryResolveApplicationScreensQuestion(question)
        ?? TryResolveExplicitCatalogQuestion(question)
        ?? TryResolveCompanyCodeCatalogQuestion(question)
        ?? TryResolveTypoUserListFollowup(question, context)
        // A bare entity name is an approved follow-up when a live context
        // exists; keep that context ahead of the general catalog resolver.
        // Explicit catalog requests (for example, "Dame todos los roles")
        // still win above this branch.
        ?? TryResolveSelectedUserRoleFollowup(question, context)
        ?? TryResolveRoleScreensQuestion(question)
        ?? TryResolveNamedRoleScreensQuestion(question)
        ?? TryResolveScreenApplicationQuestion(question, context)
        ?? TryResolveGrantedRoleScreensQuestion(question)
        ?? TryResolveSelectedUserRoleQuestion(question)
        ?? TryResolveApplicationScreensQuestion(question)
        ?? TryResolveAllCompanyApplicationsQuestion(question)
        ?? TryResolveEnabledApplicationUsersQuestion(question)
        ?? TryResolveUnscopedUserRoleListingQuestion(question)
        ?? TryResolveScreenRolesQuestion(question)
        ?? TryResolveExplicitUserRoleQuestion(question)
        ?? TryResolveRoleScreenContextQuestion(question, context)
        ?? TryResolveUnscopedUsersForRoleQuestion(question)
        // A request for a role description is a catalog lookup, not the
        // generic APPLICATION_ROLE relationship. Resolve it before the broad
        // relation parser so older approved SPs keep receiving ROLE_DESCRIPTION.
        ?? TryResolveRoleDescriptionQuestion(question)
        // Resolve explicit deictic and user/app relation frames before the
        // broad grammar can mistake “esta aplicación” or “este usuario” for data.
        ?? TryResolveCurrentContextQuestion(question, context)
        ?? TryResolveUsersForKnownApplicationRoleQuestion(question)
        ?? TryResolveUserVisibleScreensQuestion(question)
        ?? TryResolveUserApplicationsQuestion(question)
        // A named user search scoped to an explicit application is the
        // application→users direction, with both existing filters preserved.
        // Resolve it before the broad relation parser, which treats an
        // application suffix on APPLICATION_USER as unsupported by itself.
        ?? TryResolveNamedUserQuestion(question)
        ?? TryResolveNamedApplicationScreenQuestion(question)
        ?? TryResolveApplicationCatalogSearchQuestion(question)
        ?? RagChatCatalogLanguage.ParseRelation(question)
        ?? TryResolveRoleCatalogQuestion(question)
        ?? TryResolveVisibilityDiagnosisQuestion(question)
        ?? TryResolveUserAccessQuestion(question)
        ?? TryResolveUserApplicationsQuestion(question)
        ?? TryResolveUserDevicesQuestion(question)
        ?? TryResolveApplicationUserListingQuestion(question)
        ?? TryResolveUsersForRoleQuestion(question)
        ?? TryResolveRoleUserQuestion(question)
        ?? TryResolveUserRoleListingQuestion(question)
        ?? TryResolveUserContactQuestion(question)
        ?? TryResolveApplicationCompaniesQuestion(question)
        ?? TryResolveCompanyApplicationsQuestion(question)
        ?? TryResolveApplicationScreensQuestion(question)
        ?? TryFollowUp(question, context)
        ?? TryResolveUnscopedAll(question, context)
        ?? TryResolveEntityCatalogListingQuestion(question);
        return intent is null ? null : NormalizeRoleUserLookup(question, intent);
    }

    private static async Task<RagChatIntent> RefineImplicitRoleSourceAsync(
        string question, RagChatIntent intent,
        Func<RagChatEntityType, CancellationToken, Task<IReadOnlyList<RagExplorerRow>>> listCatalog,
        CancellationToken ct)
    {
        if (intent is not { Intent: "query", RelationCode: "SCREEN_ROLE", DirectionCode: "LEFT_TO_RIGHT",
                SourceEntityType: RagChatEntityType.SCREEN, NeedsClarification: false } ||
            intent.CatalogEntityType is not null || intent.ListEntityOnly || !string.IsNullOrWhiteSpace(intent.ApplicationQuery))
            return intent;

        // Only the original implicit "roles de X" frame is eligible. Explicit
        // screen/application/user frames keep their existing resolver and filters.
        var listingVerbs = string.Join("|", RagChatCatalogLanguage.ListingVerbs
            .OrderByDescending(verb => verb.Length).Select(Regex.Escape));
        var match = Regex.Match(NormalizeText(question.Trim()),
            $@"^¿?\s*(?:(?:que|cuales\s+son|{listingVerbs})\s+)?(?:los\s+)?roles?\s+de\s+(?<identifier>.+?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return intent;
        var identifier = match.Groups["identifier"].Value.Trim();
        if (identifier.Length is 0 or > 100 || Regex.IsMatch(identifier,
            @"^(?:(?:la|el)\s+)?(?:pantalla|vista|aplicacion|aplicación|app)\s+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return intent;

        var applications = await listCatalog(RagChatEntityType.APPLICATION, ct);
        var exactApplications = applications.Where(row =>
            string.Equals(row.LeftCode, identifier, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(NormalizeText(row.LeftName ?? string.Empty), NormalizeText(identifier), StringComparison.Ordinal)).ToArray();
        if (exactApplications.Length == 0) return intent;
        if (exactApplications.Length > 1)
            return ImplicitRoleSourceClarification("¿Cuál es el código único de la aplicación que quieres consultar?");

        var screens = await listCatalog(RagChatEntityType.SCREEN, ct);
        return ResolveImplicitApplicationRoleSource(intent, exactApplications[0].LeftCode!, identifier,
            exactApplications[0].LeftName ?? exactApplications[0].LeftCode!, screens);
    }

    private static RagChatIntent ResolveImplicitApplicationRoleSource(
        RagChatIntent original, string applicationCode, string identifier, string applicationName,
        IReadOnlyList<RagExplorerRow> screens)
    {
        var applicationIdentifiers = new[] { applicationCode, applicationName, identifier };
        if (screens.Any(row => applicationIdentifiers.Any(value =>
            string.Equals(row.LeftCode, value, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(NormalizeText(row.LeftName ?? string.Empty), NormalizeText(value), StringComparison.Ordinal))))
            return ImplicitRoleSourceClarification($"¿Te refieres a la aplicación {applicationName} ({applicationCode}) o a una pantalla con ese nombre?");

        return original with
        {
            RelationCode = "APPLICATION_ROLE", DirectionCode = "LEFT_TO_RIGHT",
            SourceEntityType = RagChatEntityType.APPLICATION, OutputEntityType = RagChatEntityType.ROLE,
            ApplicationQuery = applicationCode, SubjectQuery = null, ScreenQuery = null
        };
    }

    private static RagChatIntent ImplicitRoleSourceClarification(string text) => new("query", null, null, null)
    {
        RelationCode = "NONE", NeedsClarification = true, ClarificationText = text
    };

    private async Task<IReadOnlyList<RagExplorerRow>> ListRoleDescriptionsAsync(
        Guid userId, Guid appId, RagChatIntent intent, CancellationToken ct)
    {
        var roleRows = await _repository.ListEntitiesAsync(userId, appId, RagChatEntityType.ROLE, ct);
        var applicationRows = await _repository.ListEntitiesAsync(userId, appId, RagChatEntityType.APPLICATION, ct);
        var applications = applicationRows
            .Where(row => !string.IsNullOrWhiteSpace(row.LeftCode))
            .ToDictionary(row => row.LeftCode!, StringComparer.OrdinalIgnoreCase);

        var requestedApplication = string.IsNullOrWhiteSpace(intent.ApplicationQuery)
            ? null
            : CanonicalizeApplicationQuery(intent.ApplicationQuery);
        var matchingApplication = requestedApplication is null
            ? null
            : applicationRows.FirstOrDefault(row =>
                string.Equals(row.LeftCode, requestedApplication, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(row.LeftName, requestedApplication, StringComparison.OrdinalIgnoreCase));
        if (requestedApplication is not null && matchingApplication is null)
            return Array.Empty<RagExplorerRow>();

        var subject = NormalizeText(intent.SubjectQuery ?? string.Empty);
        return roleRows
            .Where(row => requestedApplication is null ||
                string.Equals(row.AppName, matchingApplication!.LeftCode, StringComparison.OrdinalIgnoreCase))
            .Where(row => subject.Length == 0 ||
                NormalizeText(row.LeftName ?? string.Empty).Contains(subject, StringComparison.Ordinal) ||
                NormalizeText(row.Detail ?? string.Empty).Contains(subject, StringComparison.Ordinal))
            .Select(row => row with
            {
                LeftCode = row.LeftIdentity ?? row.LeftCode,
                AppName = row.AppName is not null && applications.TryGetValue(row.AppName, out var application)
                    ? application.LeftName
                    : row.AppName
            })
            .ToArray();
    }

    private static readonly Regex ExplicitEmail = new(@"(?<![\w.+-])[\w.+-]+@[\w.-]+\.[A-Za-z]{2,}(?![\w.-])", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex NoMatchEmail = new(@"(?<![\w.+-])[\w.+-]+@[\w.-]+\.[A-Za-z]{2,}(?![\w-])", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static bool HasIncompleteExplicitUserIdentifier(string question, RagChatIntent intent)
    {
        if (intent.RelationCode is not ("ROLE_USER" or "APPLICATION_USER" or "USER_DEVICE" or "USER_VISIBLE_SCREENS" or "COMPANY_APPLICATION_USER")) return false;
        var emails = ExplicitEmail.Matches(question).Select(match => match.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return emails.Length == 1 && !string.Equals(intent.SubjectQuery?.Trim(), emails[0], StringComparison.OrdinalIgnoreCase);
    }

    private static bool PreservesAgentIdentifiers(string original, string reformulated, RagChatIntent intent)
    {
        foreach (Match email in ExplicitEmail.Matches(original))
            if (!reformulated.Contains(email.Value, StringComparison.Ordinal) ||
                !string.Equals(intent.SubjectQuery?.Trim(), email.Value, StringComparison.OrdinalIgnoreCase)) return false;
        var originalApplication = ExtractExplicitApplicationMention(original);
        if (originalApplication is not null)
        {
            if (!reformulated.Contains(originalApplication, StringComparison.OrdinalIgnoreCase)) return false;
            if (string.IsNullOrWhiteSpace(intent.ApplicationQuery) && string.IsNullOrWhiteSpace(intent.CompanyQuery)) return false;
        }
        return IsGroundedIntent(original, intent);
    }

    private static bool PreservesNamedUserLookupTerm(string original, string reformulated, RagChatIntent intent)
    {
        if (!TryExtractNamedUserSearch(original, allowKnownTypos: true, out var originalSubject, out var originalApplication))
            return true;
        if (!TryExtractNamedUserSearch(reformulated, allowKnownTypos: false, out var reformulatedSubject, out var reformulatedApplication))
            return false;
        return string.Equals(originalSubject, reformulatedSubject, StringComparison.Ordinal) &&
            string.Equals(CanonicalizeApplicationQuery(originalApplication), CanonicalizeApplicationQuery(reformulatedApplication), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(intent.SubjectQuery?.Trim(), originalSubject, StringComparison.Ordinal) &&
            (originalApplication is null || string.Equals(CanonicalizeApplicationQuery(intent.ApplicationQuery), CanonicalizeApplicationQuery(originalApplication), StringComparison.OrdinalIgnoreCase));
    }

    private static Task<IReadOnlyList<RagExplorerRow>> ExecuteSingleAcceptedCatalogRetryAsync(
        Func<Task<IReadOnlyList<RagExplorerRow>>> catalogLookup) => catalogLookup();

    private static bool TryExtractNamedUserSearch(string question, bool allowKnownTypos, out string subject, out string? application)
    {
        subject = string.Empty;
        application = null;
        var userWord = allowKnownTypos ? @"(?:usuario|ussuario|ususario)" : @"usuario";
        var match = Regex.Match(question.Trim(),
            $@"^(?:busca(?:r)?|dame|tr[aá]eme|traeme|traime|trae)\s+(?:(?:a|al)\s+)?(?:(?:el|la)\s+)?{userWord}\s+(?:de\s+)?(?<subject>.+?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return false;
        var value = match.Groups["subject"].Value.Trim().TrimEnd('.', '?', '!');
        var app = Regex.Match(value,
            @"^(?<subject>.+?)\s+en\s+(?<application>[\p{L}\p{N}][\p{L}\p{N}\s_-]*)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (app.Success)
        {
            value = app.Groups["subject"].Value.Trim();
            application = app.Groups["application"].Value.Trim();
        }
        if (value.Length is 0 or > 100) return false;
        subject = value;
        return true;
    }

    private static string SafeAgentMessage(string message, string question) =>
        Regex.IsMatch(message, @"^\s*Consulta interpretada para validaci[oó]n en el cat[aá]logo\.?\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            ? TryExtractNamedUserSearch(question, allowKnownTypos: true, out _, out _)
                ? "No pude corregir esa consulta de usuario con seguridad; no realicé la búsqueda."
                : "¿Qué consulta de accesos quieres realizar?"
            : message;

    private static bool IsGroundedIntent(string question, RagChatIntent intent)
    {
        if (intent.Intent != "query" || intent.RelationCode is not ("ROLE_USER" or "APPLICATION_USER" or "USER_DEVICE" or "USER_VISIBLE_SCREENS" or "COMPANY_APPLICATION_USER")) return true;
        var emails = ExplicitEmail.Matches(question).Select(match => match.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (emails.Length > 0 && (emails.Length != 1 || !string.Equals(intent.SubjectQuery?.Trim(), emails[0], StringComparison.Ordinal))) return false;

        var mentionedApplication = ExtractExplicitApplicationMention(question);
        var appScopedRelation = intent.RelationCode is "APPLICATION_SCREEN" or "SCREEN_ROLE" or "ROLE_USER" or "APPLICATION_USER" or "USER_VISIBLE_SCREENS" or "APPLICATION_ROLE" or "COMPANY_SCREEN" or "COMPANY_ROLE" or "COMPANY_APPLICATION_USER";
        if (mentionedApplication is not null && appScopedRelation && string.IsNullOrWhiteSpace(intent.ApplicationQuery)) return false;
        return true;
    }

    private static string? ExtractExplicitApplicationMention(string question)
    {
        var explicitLabel = Regex.Match(question,
            @"\b(?:la\s+)?(?:aplicaci[oó]n|app)\s+(?<application>[\p{L}\p{N}][\p{L}\p{N}\p{M} ._&'’()/-]{0,99}?)(?=[?.!;]|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (explicitLabel.Success) return explicitLabel.Groups["application"].Value.Trim();

        var terminalFilter = Regex.Match(question.Trim(),
            @"\b(?:en|de)\s+(?<application>[\p{L}\p{N}][\p{L}\p{N}\p{M} ._&'’()/-]{0,99}?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return terminalFilter.Success ? terminalFilter.Groups["application"].Value.Trim() : null;
    }

    private static RagChatIntent RestoreExplicitRoleUserFilters(string original, string reformulated, RagChatIntent intent)
    {
        if (intent.Intent != "query" || intent.RelationCode != "ROLE_USER" || intent.DirectionCode != "RIGHT_TO_LEFT") return intent;

        var emails = ExplicitEmail.Matches(original).Select(match => match.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (emails.Length == 1 && reformulated.Contains(emails[0], StringComparison.OrdinalIgnoreCase))
            intent = intent with { SubjectQuery = emails[0] };

        var applicationMention = TryResolveUsersForRoleQuestion(original)?.ApplicationQuery
            ?? ExtractExplicitApplicationMention(original);
        if (!string.IsNullOrWhiteSpace(applicationMention))
        {
            if (reformulated.Contains(applicationMention, StringComparison.OrdinalIgnoreCase))
            {
                var currentApplication = CanonicalizeApplicationQuery(intent.ApplicationQuery);
                if (string.IsNullOrWhiteSpace(currentApplication))
                    intent = intent with { ApplicationQuery = CanonicalizeApplicationQuery(applicationMention) };
            }
        }

        return intent;
    }

    private static bool IsSafeNoMatch(string? value, string question) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 300 &&
        !Regex.IsMatch(value.Trim(), @"[\r\n\p{Cc}\u2028\u2029]", RegexOptions.CultureInvariant) &&
        !Regex.IsMatch(value, @"https?://|www\.|\b\d+\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) &&
        NoMatchEmail.Matches(value).All(match => ExplicitEmail.Matches(question).Any(source =>
            string.Equals(source.Value, match.Value, StringComparison.OrdinalIgnoreCase)));

    private static string BuildClassifierQuestion(string question, RagChatIntent? contextualIntent)
    {
        if (contextualIntent is null) return question;
        return $"Pregunta actual: {question}\nContexto estructurado vigente (filtros obligatorios): " +
            $"relationCode={contextualIntent.RelationCode}; directionCode={contextualIntent.DirectionCode}; " +
            $"subjectQuery={contextualIntent.SubjectQuery ?? "null"}; companyQuery={contextualIntent.CompanyQuery ?? "null"}; " +
            $"applicationQuery={contextualIntent.ApplicationQuery ?? "null"}.";
    }

    private sealed record OriginValidation(IReadOnlyList<RagExplorerRow> Rows, string? Clarification);

    private static OriginValidation ValidateExplicitOrigin(RagChatIntent intent, IReadOnlyList<RagExplorerRow> rows)
    {
        if (intent.SourceEntityType is not { } sourceType || rows.Count == 0)
            return new(rows, null);
        var sourceQuery = sourceType switch
        {
            RagChatEntityType.COMPANY => intent.CompanyQuery,
            RagChatEntityType.APPLICATION => intent.ApplicationQuery,
            _ => intent.SubjectQuery
        };
        if (string.IsNullOrWhiteSpace(sourceQuery))
            return new(rows, $"¿Qué {RagChatCatalogLanguage.For(sourceType).Name.ToLowerInvariant()} quieres consultar?");

        var exactRows = rows.Where(row => OriginValues(row, sourceType, intent).Any(value => SameCatalogValue(value, sourceQuery)) &&
            AdditionalApplicationMatches(row, intent, sourceType)).ToArray();
        if (exactRows.Length == 0)
        {
            var candidates = rows.Select(row => OriginLabel(row, sourceType, intent))
                .Where(label => !string.IsNullOrWhiteSpace(label)).Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToArray();
            var entityName = RagChatCatalogLanguage.For(sourceType).Name.ToLowerInvariant();
            var appMismatch = intent.ApplicationQuery is not null && sourceType != RagChatEntityType.APPLICATION;
            var prompt = appMismatch && rows.Any(row => OriginValues(row, sourceType, intent).Any(value => SameCatalogValue(value, sourceQuery)))
                ? $"¿En cuál aplicación quieres consultar {entityName} {sourceQuery}?"
                : $"¿A cuál {entityName} te refieres?";
            if (candidates.Length > 0) prompt += " Coincidencias: " + string.Join("; ", candidates) + ".";
            return new(rows, prompt.Length <= 300 ? prompt : prompt[..297] + "...");
        }

        var sourceIdentities = exactRows.Select(row => SourceCandidateKey(row, sourceType, intent))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (sourceIdentities.Length > 1)
        {
            var candidates = exactRows.Select(row => OriginLabel(row, sourceType, intent))
                .Where(label => !string.IsNullOrWhiteSpace(label)).Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToArray();
            var roleScreenAmbiguity = sourceType == RagChatEntityType.ROLE &&
                intent.RelationCode == "SCREEN_ROLE" && intent.DirectionCode == "RIGHT_TO_LEFT" &&
                string.IsNullOrWhiteSpace(intent.ApplicationQuery);
            var screenApplicationAmbiguity = sourceType == RagChatEntityType.SCREEN &&
                intent.RelationCode == "SCREEN_ROLE" && intent.DirectionCode == "LEFT_TO_RIGHT" &&
                string.IsNullOrWhiteSpace(intent.ApplicationQuery) && exactRows.Select(ScreenApplicationScope)
                    .Where(scope => !string.IsNullOrWhiteSpace(scope)).Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any();
            var prompt = roleScreenAmbiguity
                ? $"Ese rol aparece en más de una aplicación. ¿En qué aplicación quieres consultar las pantallas de {sourceQuery}?"
                : screenApplicationAmbiguity
                ? $"Esa pantalla aparece en más de una aplicación. ¿En qué aplicación quieres consultar los roles de {sourceQuery}?"
                : $"¿A cuál {RagChatCatalogLanguage.For(sourceType).Name.ToLowerInvariant()} te refieres?";
            if (candidates.Length > 0) prompt += " Coincidencias: " + string.Join("; ", candidates) + ".";
            return new(rows, prompt.Length <= 300 ? prompt : prompt[..297] + "...");
        }
        return new(exactRows, null);
    }

    private static string SourceCandidateKey(RagExplorerRow row, RagChatEntityType sourceType, RagChatIntent intent)
    {
        var identity = row.LeftIdentity ?? row.LeftCode ?? row.LeftName ?? string.Empty;
        if (sourceType != RagChatEntityType.SCREEN || intent.RelationCode != "SCREEN_ROLE" || intent.DirectionCode != "LEFT_TO_RIGHT")
            return identity;
        // Chat_ExploreAccess returns screen code/title and application code in Detail,
        // without LeftIdentity/AppName. Code alone is not unique across applications.
        return $"{identity.Length}:{identity}{ScreenApplicationScope(row)}";
    }

    private static string ScreenApplicationScope(RagExplorerRow row) =>
        !string.IsNullOrWhiteSpace(row.AppName) ? row.AppName : row.Detail ?? string.Empty;

    private static bool ShouldBuildSelectableUserHomonymClarification(
        RagChatIntent intent,
        IReadOnlyList<RagExplorerRow> rows)
    {
        if (intent.SourceEntityType != RagChatEntityType.USER) return false;
        if (intent.RelationCode == "ROLE_USER") return true;
        return intent is { RelationCode: "APPLICATION_USER", DirectionCode: "RIGHT_TO_LEFT" } &&
            FindHomonyms(intent, rows) is not null;
    }

    private static IEnumerable<string> OriginValues(RagExplorerRow row, RagChatEntityType sourceType, RagChatIntent intent)
    {
        switch (sourceType)
        {
            case RagChatEntityType.COMPANY:
            case RagChatEntityType.APPLICATION:
                if (row.LeftName is not null) yield return row.LeftName;
                if (row.LeftCode is not null) yield return row.LeftCode;
                yield break;
            case RagChatEntityType.SCREEN:
                if (row.LeftName is not null) yield return row.LeftName;
                if (row.LeftCode is not null) yield return row.LeftCode;
                yield break;
            case RagChatEntityType.ROLE:
                if (row.LeftName is not null) yield return row.LeftName;
                yield break;
            case RagChatEntityType.USER:
                if (row.LeftName is not null) yield return row.LeftName;
                if (row.LeftCode is not null) yield return row.LeftCode;
                // The existing SP searches email, but does not return it; accept only a complete address.
                if (ExplicitEmail.IsMatch(intent.SubjectQuery ?? string.Empty)) yield return intent.SubjectQuery!;
                yield break;
            case RagChatEntityType.DEVICE:
                if (row.LeftName is not null)
                {
                    yield return row.LeftName;
                    var platform = Regex.Match(row.LeftName, @"\((?<value>[^()]*)\)", RegexOptions.CultureInvariant);
                    if (platform.Success) yield return platform.Groups["value"].Value;
                }
                if (row.Detail is not null)
                {
                    yield return row.Detail;
                    const string prefix = "Versión registrada ";
                    if (row.Detail.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) yield return row.Detail[prefix.Length..];
                }
                yield break;
        }
    }

    private static bool AdditionalApplicationMatches(RagExplorerRow row, RagChatIntent intent, RagChatEntityType sourceType)
    {
        if (sourceType == RagChatEntityType.APPLICATION || string.IsNullOrWhiteSpace(intent.ApplicationQuery)) return true;
        if (intent.RelationCode is not ("APPLICATION_USER" or "APPLICATION_SCREEN" or "ROLE_USER" or "SCREEN_ROLE" or "USER_VISIBLE_SCREENS" or "APPLICATION_ROLE" or "COMPANY_SCREEN" or "COMPANY_ROLE" or "COMPANY_APPLICATION_USER")) return false;
        // SQL ya aplica el filtro. Revalidamos la aplicación cuando el resultado
        // incluye su ámbito, admitiendo código/nombre con espacios o puntuación distintos.
        var application = row.AppName;
        if (string.IsNullOrWhiteSpace(application) && sourceType == RagChatEntityType.USER &&
            intent.RelationCode == "APPLICATION_USER")
            application = row.RightName ?? row.RightCode;
        if (string.IsNullOrWhiteSpace(application) && sourceType == RagChatEntityType.SCREEN &&
            intent.RelationCode == "APPLICATION_SCREEN")
            application = row.RightName ?? row.RightCode;
        if (string.IsNullOrWhiteSpace(application) && intent.RelationCode is "ROLE_USER" or "SCREEN_ROLE" or "APPLICATION_ROLE" or "COMPANY_ROLE" or "COMPANY_SCREEN" or "COMPANY_APPLICATION_USER")
            application = ExtractApplicationFromDetail(row.Detail);
        if (string.IsNullOrWhiteSpace(application) &&
            Regex.IsMatch(row.Detail ?? string.Empty, @"^[\p{L}\p{N}_-]{2,100}$", RegexOptions.CultureInvariant))
            application = row.Detail;
        // The stored procedure already applied @ApplicationQuery. If a relation
        // row omits application metadata, do not discard its result by comparing
        // an unrelated detail/description string to the requested application.
        return string.IsNullOrWhiteSpace(application) || SameApplicationValue(application, intent.ApplicationQuery);
    }

    private static bool SameApplicationValue(string value, string expected)
    {
        static string Key(string input)
        {
            var normalized = NormalizeText(input);
            normalized = Regex.Replace(normalized, @"\b(?:aplicacion|application)\b", "app", RegexOptions.CultureInvariant);
            return new string(normalized.Where(char.IsLetterOrDigit).ToArray());
        }
        var actualKey = Key(value);
        var expectedKey = Key(expected);
        if (actualKey.Length == 0 || expectedKey.Length == 0) return false;
        if (string.Equals(actualKey, expectedKey, StringComparison.OrdinalIgnoreCase)) return true;
        var canonicalActual = CanonicalizeApplicationQuery(value);
        var canonicalExpected = CanonicalizeApplicationQuery(expected);
        return string.Equals(Key(canonicalActual ?? value), Key(canonicalExpected ?? expected), StringComparison.OrdinalIgnoreCase);
    }

    private static bool SameCatalogValue(string value, string expected)
    {
        static string Clean(string input) => NormalizeText(input.Trim().TrimEnd('.', ',', '?', '!', ';', ':'));
        return string.Equals(Clean(value), Clean(expected), StringComparison.OrdinalIgnoreCase);
    }

    private static string OriginLabel(RagExplorerRow row, RagChatEntityType sourceType, RagChatIntent intent)
    {
        var label = row.LeftName ?? RagChatCatalogLanguage.For(sourceType).Name;
        if (sourceType != RagChatEntityType.ROLE && !string.IsNullOrWhiteSpace(row.LeftCode) &&
            !string.Equals(row.LeftCode, label, StringComparison.OrdinalIgnoreCase)) label += $" ({row.LeftCode})";
        var app = row.AppName ?? (intent.RelationCode is "ROLE_USER" or "SCREEN_ROLE" or "APPLICATION_ROLE" or "COMPANY_ROLE" or "COMPANY_SCREEN" or "COMPANY_APPLICATION_USER" ? ExtractApplicationFromDetail(row.Detail) : null);
        if (string.IsNullOrWhiteSpace(app) && sourceType == RagChatEntityType.SCREEN &&
            intent.RelationCode == "SCREEN_ROLE" && intent.DirectionCode == "LEFT_TO_RIGHT")
            app = ScreenApplicationScope(row);
        if (string.IsNullOrWhiteSpace(app) && sourceType == RagChatEntityType.ROLE && intent.RelationCode == "SCREEN_ROLE")
            app = row.Detail;
        if (!string.IsNullOrWhiteSpace(app) && !label.Contains(app, StringComparison.OrdinalIgnoreCase)) label += $" · {app}";
        return label;
    }

    private static string? ExtractApplicationFromDetail(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) return null;
        var match = Regex.Match(detail, @"^Aplicación\s+(.+?)(?:\s+·\s+Descripción:|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;
        var value = match.Groups[1].Value.Trim();
        var parenthesis = Regex.Match(value, @"\((?<code>[^()]*)\)\s*$", RegexOptions.CultureInvariant);
        return parenthesis.Success ? parenthesis.Groups["code"].Value.Trim() : value;
    }

    private static bool TryPreserveContextualFilters(
        RagChatIntent candidate, RagChatIntent contextualIntent, out RagChatIntent preserved)
    {
        preserved = candidate;
        if (!string.Equals(candidate.RelationCode, contextualIntent.RelationCode, StringComparison.Ordinal) ||
            !string.Equals(candidate.DirectionCode, contextualIntent.DirectionCode, StringComparison.Ordinal) ||
            !ContextFilterMatches(candidate.SubjectQuery, contextualIntent.SubjectQuery) ||
            !ContextFilterMatches(candidate.CompanyQuery, contextualIntent.CompanyQuery) ||
            !ContextFilterMatches(candidate.ApplicationQuery, contextualIntent.ApplicationQuery))
            return false;

        preserved = candidate with
        {
            SubjectQuery = contextualIntent.SubjectQuery,
            CompanyQuery = contextualIntent.CompanyQuery,
            ApplicationQuery = contextualIntent.ApplicationQuery,
            ListEntityOnly = contextualIntent.ListEntityOnly
        };
        return true;
    }

    private static bool ContextFilterMatches(string? candidate, string? required) =>
        required is null
            ? candidate is null
            : candidate is null || string.Equals(candidate.Trim(), required.Trim(), StringComparison.OrdinalIgnoreCase);

    private async Task<IActionResult> SaveAnswer(Guid user, Guid app, Guid? id, string question, string answer,
        string intent, RagChatIntent? context, CancellationToken ct, RagChatPresentation? presentation = null)
    {
        presentation ??= new RagChatPresentation(intent == "clarify" ? "clarification" : "message", answer);
        var conversationId = await _repository.SaveConversationTurnAsync(user, app, id, question, answer, intent, ct, presentation);
        if (TryGetTokenExpiry(out var expiry))
            await _repository.SaveContextAsync(user, app, conversationId, context, expiry, ct);

        return Ok(new RagChatResponse(conversationId, intent, answer, [], [], intent == "clarify", presentation));
    }

    private static string ResponseIntentForCatalog(RagChatIntent intent) =>
        intent.CatalogEntityType == RagChatEntityType.COMPANY && intent.ListEntityOnly
            ? nameof(RagChatEntityType.COMPANY)
            : intent.RelationCode;

    private bool TryGetTokenExpiry(out DateTime expiry){expiry=default;var claim=User.FindFirst(JwtRegisteredClaimNames.Exp)?.Value??User.FindFirst("exp")?.Value;if(!long.TryParse(claim,out var seconds))return false;try{expiry=DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;return expiry>DateTime.UtcNow;}catch(ArgumentOutOfRangeException){return false;}}
    private bool TryGetOperator(out Guid user,out Guid app){var id=User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value??User.FindFirst(ClaimTypes.NameIdentifier)?.Value;user=Guid.Empty;app=Guid.Empty;return Guid.TryParse(id,out user)&&Guid.TryParse(User.FindFirst("applicationId")?.Value,out app);}

    private static RagChatIntent? TryResolveVisibilityDiagnosisQuestion(string question)
    {
        var normalized = NormalizeText(question);
        if (!Regex.IsMatch(normalized, @"\bpor que\b.*\bno (?:puede\s+)?(?:ver|ve|visualiza|aparece|tiene acceso)\b", RegexOptions.CultureInvariant)) return null;
        return new RagChatIntent("out_of_scope", null, null, null);
    }

    private static RagChatIntent? TryResolveUserAccessQuestion(string question)
    {
        var normalized = NormalizeText(question.Trim());
        var match = Regex.Match(normalized,
            @"^¿?\s*(?:que|cuales)\s+accesos?\s+tiene\s+(?:(?:el\s+)?(?:usuarios?|cuentas?)\s+)?(?<user>.+?)(?:\s+en\s+(?:(?:la\s+)?(?:aplicacion|app)\s+)?(?<application>[\p{L}\p{N}][\p{L}\p{N}\s_-]*?))?[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;
        var user = match.Groups["user"].Value.Trim().TrimEnd('.', '?', '!');
        var application = match.Groups["application"].Success
            ? CanonicalizeApplicationQuery(match.Groups["application"].Value.Trim().TrimEnd('.', '?', '!'))
            : null;
        if (user.Length is 0 or > 100 || application?.Length > 100) return null;
        var applicationFilter = application?.ToUpperInvariant();
        var clarification = applicationFilter is null
            ? "¿Quieres consultar las aplicaciones habilitadas, los roles asignados o las pantallas visibles para ese usuario?"
            : $"¿Quieres consultar las aplicaciones habilitadas, los roles asignados o las pantallas visibles para ese usuario en {applicationFilter}?";
        return new RagChatIntent("query", null, user, null)
        {
            RelationCode = "APPLICATION_USER", DirectionCode = "RIGHT_TO_LEFT",
            ApplicationQuery = applicationFilter, ListEntityOnly = false,
            NeedsClarification = true, ClarificationText = clarification
        };
    }

    private static RagChatIntent? TryResolveCurrentContextQuestion(string question, RagChatContext? context)
    {
        if (context is null || context.ExpiresAtUtc <= DateTime.UtcNow) return null;
        var normalized = NormalizeText(question.Trim());
        if (Regex.IsMatch(normalized, @"^¿?\s*(?:que|cuales)\s+usuarios?\s+estan\s+habilitados\s+en\s+(?:esta|la)\s+aplicacion[?.!]*$", RegexOptions.CultureInvariant) &&
            context.RelationCode == "APPLICATION_USER" && !string.IsNullOrWhiteSpace(context.ApplicationQuery))
            return new RagChatIntent("query", null, context.SubjectQuery, null)
            {
                RelationCode = "APPLICATION_USER", DirectionCode = "LEFT_TO_RIGHT",
                ApplicationQuery = context.ApplicationQuery, ListEntityOnly = true
            };

        if (Regex.IsMatch(normalized, @"^¿?\s*en\s+que\s+aplicaciones\s+esta\s+habilitado\s+este\s+usuario[?.!]*$", RegexOptions.CultureInvariant) &&
            context.RelationCode == "APPLICATION_USER" && context.DirectionCode == "RIGHT_TO_LEFT" && !string.IsNullOrWhiteSpace(context.SubjectQuery))
            return new RagChatIntent("query", null, context.SubjectQuery, null)
            {
                RelationCode = "APPLICATION_USER", DirectionCode = "RIGHT_TO_LEFT", ListEntityOnly = true
            };

        if (Regex.IsMatch(normalized, @"^¿?\s*(?:que|cuales)\s+dispositivos\s+tiene\s+registrados\s+este\s+usuario[?.!]*$", RegexOptions.CultureInvariant) &&
            context.RelationCode == "USER_DEVICE" && context.DirectionCode == "RIGHT_TO_LEFT" && !string.IsNullOrWhiteSpace(context.SubjectQuery))
            return new RagChatIntent("query", null, context.SubjectQuery, null)
            {
                RelationCode = "USER_DEVICE", DirectionCode = "RIGHT_TO_LEFT", ListEntityOnly = true
            };

        return null;
    }

    private static RagChatIntent? TryResolveUserApplicationsQuestion(string question)
    {
        var enabledApplicationsForExplicitUser = Regex.Match(question.Trim(),
            @"^¿?\s*en\s+(?:qué|que)\s+aplicaciones\s+(?:está|esta)\s+habilitado\s+(?:(?:el\s+)?(?:usuario|cuenta)\s+)?(?<user>.+?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (enabledApplicationsForExplicitUser.Success)
        {
            var explicitUser = enabledApplicationsForExplicitUser.Groups["user"].Value.Trim().TrimEnd('.', '?', '!');
            if (explicitUser.Length is 0 or > 100 ||
                explicitUser.Equals("este usuario", StringComparison.OrdinalIgnoreCase) ||
                explicitUser.Equals("esta cuenta", StringComparison.OrdinalIgnoreCase)) return null;
            return new RagChatIntent("query", null, explicitUser, null)
            {
                RelationCode = "APPLICATION_USER", DirectionCode = "RIGHT_TO_LEFT",
                SourceEntityType = RagChatEntityType.USER, OutputEntityType = RagChatEntityType.APPLICATION,
                ListEntityOnly = false
            };
        }

        var match = Regex.Match(question.Trim(),
            @"^¿?\s*(?:a\s+)?(?:qué|que|cuáles|cuales)\s+aplicaciones\s+(?:tiene\s+acceso|tiene)\s+(?:(?:el\s+)?(?:usuarios?|cuentas?)\s+)?(?<user>.+?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;
        var user = match.Groups["user"].Value.Trim().TrimEnd('.', '?', '!');
        if (user.Length is 0 or > 100 || user.Contains("este usuario", StringComparison.Ordinal)) return null;
        return new RagChatIntent("query", null, user, null)
        {
            RelationCode = "APPLICATION_USER", DirectionCode = "RIGHT_TO_LEFT",
            SourceEntityType = RagChatEntityType.USER, OutputEntityType = RagChatEntityType.APPLICATION
        };
    }

    private static RagChatIntent? TryResolveUserVisibleScreensQuestion(string question)
    {
        var match = Regex.Match(question.Trim(),
            @"^¿?\s*(?:qué|que|cuáles|cuales)\s+pantallas\s+puede\s+ver\s+(?<user>.+?)\s+en\s+(?:(?:la\s+)?(?:aplicación|aplicacion|app)\s+)?(?<application>[\p{L}\p{N}][\p{L}\p{N}\s_-]*?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;
        var user = match.Groups["user"].Value.Trim();
        var application = match.Groups["application"].Value.Trim().TrimEnd('.', '?', '!');
        if (user.Length is 0 or > 100 || application.Length is 0 or > 100) return null;
        return new RagChatIntent("query", null, user, null)
        {
            RelationCode = "USER_VISIBLE_SCREENS", DirectionCode = "LEFT_TO_RIGHT",
            SourceEntityType = RagChatEntityType.USER, OutputEntityType = RagChatEntityType.SCREEN,
            ApplicationQuery = CanonicalizeApplicationQuery(application)
        };
    }

    private static RagChatIntent? TryResolveUserDevicesQuestion(string question)
    {
        var normalized = NormalizeText(question.Trim());
        var match = Regex.Match(normalized,
            @"^¿?\s*(?:que|cuales)\s+dispositivos\s+tiene\s+registrados\s+(?:(?:el\s+)?(?:usuarios?|cuentas?)\s+)?(?<user>.+?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;
        var user = match.Groups["user"].Value.Trim().TrimEnd('.', '?', '!');
        if (user.Length is 0 or > 100 || user.Contains("este usuario", StringComparison.Ordinal)) return null;
        return new RagChatIntent("query", null, user, null)
        {
            RelationCode = "USER_DEVICE", DirectionCode = "RIGHT_TO_LEFT"
        };
    }

    private static RagChatIntent? TryResolveNamedUserQuestion(string question)
    {
        // Singular requests for one account are a deterministic, filtered
        // catalog lookup. Keep plural application-user listings on their
        // existing resolver and preserve their current behavior.
        if (Regex.IsMatch(question,
                @"\b(?:tr[aá]eme|traeme|traime|trae|dame)\s+(?:(?:los?|las?)\s+)?usuarios?\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) &&
            !Regex.IsMatch(question,
                @"\b(?:tr[aá]eme|traeme|traime|trae|dame)\s+(?:(?:los?|las?)\s+)?usuarios?\s+(?:de|en)\s+(?:la\s+)?(?:aplicaci[oó]n|app)\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            var singular = Regex.IsMatch(question,
                @"\b(?:tr[aá]eme|traeme|traime|trae|dame)\s+(?:(?:el|la)\s+)?usuario\s+(?:de\s+)?\S",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!singular) return null;
        }
        var seed = new RagChatIntent("query", null, null, null)
        {
            RelationCode = "APPLICATION_USER",
            DirectionCode = "RIGHT_TO_LEFT",
            ListEntityOnly = true
        };
        var intent = NormalizeNamedUserLookup(question, seed);
        return intent.RelationCode == "NONE" && intent.NeedsClarification || !string.IsNullOrWhiteSpace(intent.SubjectQuery)
            ? intent
            : null;
    }

    private static bool TryGetNameSearchTokens(RagChatIntent intent, out string[] tokens)
    {
        tokens = [];
        if (intent.RelationCode is not ("APPLICATION_USER" or "ROLE_USER") ||
            (intent.RelationCode == "APPLICATION_USER" && intent.DirectionCode is not ("LEFT_TO_RIGHT" or "RIGHT_TO_LEFT")) ||
            (intent.RelationCode == "ROLE_USER" && intent.DirectionCode != "RIGHT_TO_LEFT") ||
            intent.ListEntityOnly || string.IsNullOrWhiteSpace(intent.SubjectQuery)) return false;

        var parts = intent.SubjectQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (parts.Length is < 2 or > 5 || parts.Any(part => !Regex.IsMatch(part, @"^[\p{L}\p{M}'’-]+$", RegexOptions.CultureInvariant)))
            return false;

        tokens = parts;
        return true;
    }

    private static string UserResultIdentity(RagExplorerRow row, RagChatIntent intent) =>
        intent.RelationCode == "APPLICATION_USER" && intent.DirectionCode == "LEFT_TO_RIGHT"
            ? row.RightIdentity ?? row.RightCode ?? row.RightName ?? string.Empty
            : row.LeftIdentity ?? row.LeftCode ?? row.LeftName ?? string.Empty;

    private static RagChatIntent NormalizeNamedUserLookup(string question, RagChatIntent intent)
    {
        if (intent.Intent != "query") return intent;

        var match = System.Text.RegularExpressions.Regex.Match(
            question,
            @"\b(?:busca(?:r)?|encuentra|encu[eé]ntrame|localiza|dame|tr[aá]eme|traeme|traime|trae)\s+(?:(?:a|al)\s+)?(?:(?:el|la)\s+)?(?:usuario|cuenta)\s+(?:de\s+)?(?<subject>[^?!.;\r\n]+)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (!match.Success)
            match = System.Text.RegularExpressions.Regex.Match(question.Trim(),
                @"^(?:busca(?:r)?|encuentra|encu[eé]ntrame|localiza|dame|tr[aá]eme|traeme|traime|trae)\s+(?:a|al)\s+(?<subject>[^?!.;\r\n]+?)[?.!]*$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (!match.Success) return intent;

        var subject = match.Groups["subject"].Value.Trim().Trim('"', '\'', ' ', '.', '!', '?');
        // Preserve relation phrases such as “usuarios de rol X” for the
        // relationship grammar; they are not named-person searches.
        if (Regex.IsMatch(subject, @"^(?:el\s+|la\s+)?(?:rol(?:es)?|pantalla(?:s)?|app(?:s)?|aplicaci[oó]n(?:es)?|compa[nñ][ií]a(?:s)?)\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return intent;
        var applicationQuery = intent.ApplicationQuery;
        if (!string.IsNullOrWhiteSpace(applicationQuery))
        {
            var applicationSuffix = " en " + applicationQuery.Trim();
            if (subject.EndsWith(applicationSuffix, StringComparison.OrdinalIgnoreCase))
                subject = subject[..^applicationSuffix.Length].Trim();
        }
        else
        {
            // Keep a trailing, approved application code out of the USER name
            // and preserve it as an explicit relation filter.
            var applicationSuffix = Regex.Match(subject,
                @"^(?<name>.+?)\s+en\s+(?<application>[\p{L}\p{N}][\p{L}\p{N}\s_-]*)$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (applicationSuffix.Success)
            {
                var explicitApplication = CanonicalizeApplicationQuery(applicationSuffix.Groups["application"].Value.Trim());
                if (explicitApplication is null)
                    return intent with
                    {
                        RelationCode = "NONE",
                        SubjectQuery = null,
                        ApplicationQuery = null,
                        NeedsClarification = true,
                        ClarificationText = "¿En qué aplicación quieres buscar ese usuario?"
                    };
                else
                {
                    subject = applicationSuffix.Groups["name"].Value.Trim();
                    applicationQuery = explicitApplication;
                }
            }
        }

        if (subject.Length is 0 or > 100) return intent;
        var applicationScopedUserSearch = !string.IsNullOrWhiteSpace(applicationQuery);
        return intent with
        {
            RelationCode = "APPLICATION_USER",
            DirectionCode = applicationScopedUserSearch ? "LEFT_TO_RIGHT" : "RIGHT_TO_LEFT",
            SubjectQuery = subject,
            ApplicationQuery = applicationQuery,
            SourceEntityType = applicationScopedUserSearch ? RagChatEntityType.APPLICATION : RagChatEntityType.USER,
            OutputEntityType = applicationScopedUserSearch ? RagChatEntityType.USER : RagChatEntityType.APPLICATION,
            ListEntityOnly = false,
            NeedsClarification = false
        };
    }

    private static RagChatIntent NormalizeRoleUserLookup(string question, RagChatIntent intent)
    {        if (intent.Intent == "query" && intent.RelationCode == "ROLE_USER" &&
            Regex.IsMatch(question, @"\broles?\s+(?:de|del)\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            var originalRelation = Regex.Match(question,
                @"\broles?\s+(?:de|del)\s+(?<subject>.+?)(?=\s+en\s+(?:(?:la\s+)?(?:aplicaci[oó]n|app)\s+|[\p{L}\p{N}])|[?.!]*$)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (originalRelation.Success)
            {
                var originalSubject = originalRelation.Groups["subject"].Value.Trim();
                var parenthesized = Regex.Match(originalSubject, @"\((?<identifier>[^()]+)\)", RegexOptions.CultureInvariant);
                var identifier = (parenthesized.Success ? parenthesized.Groups["identifier"].Value : Regex.Replace(originalSubject, @"^(?:(?:el|la|los|las)\s+)?(?:usuarios?|cuentas?)\s+", string.Empty, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    .Trim().TrimEnd('.', '?', '!');
                identifier = Regex.Replace(identifier, @"\s+(?:que\s+)?tenemos\b.*$", string.Empty, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Trim();
                if (identifier.Length is > 0 and <= 100)
                {
                    var originalApp = Regex.Match(question,
                        @"\ben\s+(?:(?:la\s+)?(?:aplicaci[oó]n|app)\s+)?(?<application>[\p{L}\p{N}][\p{L}\p{N}\s_-]*)[?.!]*$",
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                    var app = originalApp.Success
                        ? CanonicalizeApplicationQuery(originalApp.Groups["application"].Value.Trim())
                        : intent.ApplicationQuery;
                    return intent with { SubjectQuery = identifier, ApplicationQuery = app, NeedsClarification = false, ClarificationText = null };
                }
            }
        }
        if (intent.Intent == "query" && intent.RelationCode == "ROLE_USER" && intent.DirectionCode == "RIGHT_TO_LEFT" &&
            !string.IsNullOrWhiteSpace(intent.SubjectQuery) && string.IsNullOrWhiteSpace(intent.ApplicationQuery))
            return intent with { NeedsClarification = false, ClarificationText = null };
        if (intent.Intent != "query" || intent.RelationCode != "ROLE_USER" || intent.SourceEntityType is not null ||
            (intent.DirectionCode == "LEFT_TO_RIGHT" && TryResolveUsersForRoleQuestion(question) is not null)) return intent;

        var normalized = NormalizeText(question);
        var subjectMatch = Regex.Match(normalized,
            @"^\s*(?:(?:el|la|del|de la)\s+)?(?:usuarios?|cuentas?)\s+(?<subject>[^,;?\r\n]+?)\s*,?\s*(?:¿\s*)?que\s+roles?\s+tiene\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!subjectMatch.Success)
        {
            subjectMatch = Regex.Match(normalized,
                @"\b(?:del|de la)\s+(?:usuarios?|cuentas?)\s+(?<subject>.+?)\s+que\s+roles?\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        if (!subjectMatch.Success)
        {
            subjectMatch = Regex.Match(normalized,
                @"\bque\s+roles?\s+tiene\s+(?:(?:el|la)\s+)?(?:(?:usuarios?|cuentas?)\s+)?(?<subject>.+?)(?=\s+en\s+(?:(?:la\s+)?(?:aplicacion|app)\s+)?[\p{L}\p{N}][\p{L}\p{N}\s_-]*[?.!]*$|[;,\r\n]|[?.!]*$)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        var subject = subjectMatch.Success ? subjectMatch.Groups["subject"].Value.Trim() : intent.SubjectQuery?.Trim();
        // The normalized parser is useful for recognition but lowercases the
        // captured span. Recover explicit user identifiers from the original
        // query so codes, names, and emails retain their exact casing.
        var originalRoleSubject = Regex.Match(question,
            @"\broles?\s+(?:de|del)\s+(?<subject>.+?)(?=\s+en\s+(?:(?:la\s+)?(?:aplicaci[oó]n|app)\s+|[\p{L}\p{N}])|[?.!]*$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (originalRoleSubject.Success)
        {
            var original = originalRoleSubject.Groups["subject"].Value.Trim();
            var parenthesizedIdentifier = Regex.Match(original, @"\((?<identifier>[^()]+)\)", RegexOptions.CultureInvariant);
            subject = (parenthesizedIdentifier.Success ? parenthesizedIdentifier.Groups["identifier"].Value : original)
                .Trim().TrimEnd('.', '?', '!');
        }
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > 100) return intent;

        var applicationMatch = System.Text.RegularExpressions.Regex.Match(normalized,
            @"\ben\s+(?:(?:la\s+)?(?:aplicacion|app)\s+)?(?<application>[\p{L}\p{N}][\p{L}\p{N}\s_-]*)[?.!]*$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        var application = applicationMatch.Success
            ? CanonicalizeApplicationQuery(applicationMatch.Groups["application"].Value)
            : CanonicalizeApplicationQuery(intent.ApplicationQuery);
        if (!string.IsNullOrWhiteSpace(application)) application = application.ToUpperInvariant();

        return intent with
        {
            RelationCode = "ROLE_USER",
            DirectionCode = "RIGHT_TO_LEFT",
            SubjectQuery = subject,
            ApplicationQuery = application,
            ListEntityOnly = false,
            NeedsClarification = false
        };
    }

    private static RagChatIntent? TryResolveUsersForRoleQuestion(string question)
    {
        var match = Regex.Match(question.Trim(),
            @"^¿?\s*(?:(?:que|qué|cuales\s+son|cuáles\s+son|dime|dame|muestrame|muéstrame|muestra|trae(?:me)?|lista(?:me)?)\s+)?(?:los\s+)?usuarios?\s+(?:(?:que\s+)?tiene(?:n)?\s+(?:el\s+)?rol(?:es)?|del\s+rol|de\s+(?:el\s+)?rol)\s+(?<role>.+?)(?:\s+(?:de|en)\s+(?:(?:la\s+)?(?:aplicaci[oó]n|app)\s+)?(?<application>[\p{L}\p{N}][\p{L}\p{N}\p{M} ._&'’()/-]{0,99}?))?[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;

        var role = match.Groups["role"].Value.Trim().TrimEnd('.', '?', '!').ToUpperInvariant();
        var explicitApplication = match.Groups["application"].Success
            ? CanonicalizeApplicationQuery(match.Groups["application"].Value.Trim()).ToUpperInvariant()
            : null;
        if (role.Length is 0 or > 100 || explicitApplication?.Length > 100) return null;

        var application = explicitApplication;
        if (explicitApplication is not null)
            role = RagChatCatalogLanguage.RemoveMatchingApplicationSuffix(role, explicitApplication);
        if (role.Length is 0 or > 100) return null;

        return new RagChatIntent("query", null, role, null)
        {
            RelationCode = "ROLE_USER",
            DirectionCode = "LEFT_TO_RIGHT",
            ApplicationQuery = application,
            ListEntityOnly = false,
            NeedsClarification = false
        };
    }

    private static RagChatIntent? TryResolveUsersForKnownApplicationRoleQuestion(string question)
    {
        var intent = TryResolveUsersForRoleQuestion(question);
        if (intent is not { RelationCode: "ROLE_USER", DirectionCode: "LEFT_TO_RIGHT", ApplicationQuery: not null }) return null;
        return intent with { SourceEntityType = RagChatEntityType.ROLE, OutputEntityType = RagChatEntityType.USER };
    }

    private static RagChatIntent? TryResolveUnscopedUsersForRoleQuestion(string question)
    {
        var intent = TryResolveUsersForRoleQuestion(question);
        return intent is { RelationCode: "ROLE_USER", DirectionCode: "LEFT_TO_RIGHT", ApplicationQuery: null }
            ? intent
            : null;
    }

    private static RagChatIntent? TryResolveUnscopedUserRoleListingQuestion(string question)
    {
        var intent = TryResolveUserRoleListingQuestion(question);
        if (intent is not { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT", ApplicationQuery: null }) return null;
        return Regex.IsMatch(question, @"\b(?:usuario|cuenta)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
            ExplicitEmail.IsMatch(question)
            ? intent with { SourceEntityType = RagChatEntityType.USER, OutputEntityType = RagChatEntityType.ROLE }
            : null;
    }

    private static RagChatIntent? TryResolveExplicitUserRoleQuestion(string question)
    {
        var intent = TryResolveUserRoleListingQuestion(question);
        if (intent is not { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT", NeedsClarification: false } ||
            string.IsNullOrWhiteSpace(intent.SubjectQuery)) return null;

        // An inserted USER badge contributes its email as the explicit
        // identifier in the composer. Treat that like a parenthesized
        // disambiguator so the user→role relation is not shadowed by the
        // broader "roles ... en aplicación" parser.
        var explicitUser = ExplicitEmail.IsMatch(question) ||
            Regex.IsMatch(question, @"\([^()]+\)", RegexOptions.CultureInvariant);
        var namedUserWithApplication = intent.ApplicationQuery is not null &&
            !ExplicitEmail.IsMatch(question) &&
            !Regex.IsMatch(NormalizeText(intent.SubjectQuery), @"^(?:la|el)?\s*(?:usuarios?|cuentas?|pantallas?|aplicacion|app|roles?|companias?|empresas?|dispositivos?|vistas?)\b", RegexOptions.CultureInvariant);
        if (!explicitUser && !namedUserWithApplication) return null;

        var originalApplication = Regex.Match(question,
            @"\ben\s+(?:(?:la\s+)?(?:aplicaci[oó]n|app)\s+)?(?<application>[\p{L}\p{N}][\p{L}\p{N}\s_-]*?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var application = originalApplication.Success
            ? originalApplication.Groups["application"].Value.Trim().TrimEnd('.', '?', '!')
            : intent.ApplicationQuery;
        return intent with
        {
            SourceEntityType = RagChatEntityType.USER,
            OutputEntityType = RagChatEntityType.ROLE,
            ApplicationQuery = application
        };
    }

    private static RagChatIntent? TryResolveInsertedUserRoleApplicationDraft(string question)
    {
        // The Angular composer sends the selected USER email and explicit
        // application as part of the submitted draft (selection itself does
        // not send). Recognize that exact ROLE_USER frame before the broader
        // relation grammar can treat “roles … en aplicación” as APPLICATION_ROLE.
        var match = Regex.Match(question.Trim(),
            @"^¿?\s*roles?\s+(?<user>[\p{L}\p{N}._%+-]+@[\p{L}\p{N}.-]+\.[\p{L}]{2,})\s+en\s+(?:(?:la\s+)?(?:aplicación|aplicacion|app)\s+)(?<application>.+?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;

        var user = match.Groups["user"].Value.Trim();
        var application = match.Groups["application"].Value.Trim().TrimEnd('.', '?', '!');
        if (user.Length is 0 or > 100 || application.Length is 0 or > 100) return null;

        return new RagChatIntent("query", null, user, null)
        {
            RelationCode = "ROLE_USER",
            DirectionCode = "RIGHT_TO_LEFT",
            ApplicationQuery = CanonicalizeApplicationQuery(application),
            SourceEntityType = RagChatEntityType.USER,
            OutputEntityType = RagChatEntityType.ROLE,
            ListEntityOnly = false,
            NeedsClarification = false
        };
    }

    private static RagChatIntent? TryResolveUserRoleListingQuestion(string question)
    {
        // Resolve the explicit application catalog grammar first. The names
        // are catalog values, so they cannot be distinguished with a code list.
        if (TryResolveRoleCatalogQuestion(question) is not null) return null;

        // Prefer the shared relation grammar for ordinary role-by-user
        // requests: its source slices preserve the caller's exact casing in
        // user codes, names, and email addresses. The legacy pattern below is
        // retained for older phrasings not covered by that grammar.
        if (RagChatCatalogLanguage.ParseRelation(question) is
            { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT" } relation)
            return relation;

        var normalized = NormalizeText(question.Trim());
        var listingVerbs = string.Join("|", RagChatCatalogLanguage.ListingVerbs
            .OrderByDescending(verb => verb.Length).Select(Regex.Escape));
        var match = Regex.Match(normalized,
            $@"^¿?\s*(?:(?:{listingVerbs})\s+)?(?:todos?\s+)?(?:los\s+)?rol(?:es)?\s+(?:de|del|de la)\s+(?<subject>.+?)(?:\s+en\s+(?:(?:la\s+)?(?:aplicacion|app)\s+)?(?<application>[\p{{L}}\p{{N}}][\p{{L}}\p{{N}}\s_-]*?))?[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var roleByUserSyntax = false;
        if (!match.Success)
        {
            match = Regex.Match(normalized,
                @"^¿?\s*(?:(?:dame|dime|muestrame|muestra|trae(?:me)?|lista(?:me)?)\s+)?(?:que\s+)?rol(?:es)?\s+tiene\s+(?:(?:(?:el|la)\s+)?(?:usuarios?|cuentas?)\s+)?(?<subject>.+?)(?:\s+en\s+(?:(?:la\s+)?(?:aplicacion|app)\s+)?(?<application>[\p{L}\p{N}][\p{L}\p{N}\s_-]*?))?[?.!]*$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            roleByUserSyntax = match.Success;
        }
        if (!match.Success) return null;

        var subject = match.Groups["subject"].Value.Trim().TrimEnd('.', '?', '!');
        subject = Regex.Replace(subject, @"^(?:(?:el|la)\s+)?(?:usuarios?|cuentas?)\s+", string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Trim();
        if (Regex.IsMatch(subject, @"^(?:(?:la|el)\s+)?(?:aplicacion|app)\b", RegexOptions.CultureInvariant)) return null;
        var application = match.Groups["application"].Success
            ? CanonicalizeApplicationQuery(match.Groups["application"].Value.Trim()).ToUpperInvariant()
            : null;
        if (subject.Length is 0 or > 100 || application?.Length > 100) return null;

        return new RagChatIntent("query", null, subject, null)
        {
            RelationCode = "ROLE_USER",
            DirectionCode = "RIGHT_TO_LEFT",
            ApplicationQuery = application,
            ListEntityOnly = false,
            NeedsClarification = false
        };
    }

    private static RagChatIntent? TryResolveExplicitCatalogQuestion(string question) =>
        RagChatCatalogLanguage.Parse(question) is { IsExplicit: true } catalog ? catalog.ToIntent() : null;

    private static RagChatIntent? TryResolveEntityCatalogListingQuestion(string question) =>
        RagChatCatalogLanguage.Parse(question)?.ToIntent();

    private static RagChatIntent? TryResolveCompanyCodeCatalogQuestion(string question)
    {
        var match = Regex.Match(question,
            @"^\s*(?:busca|buscar|encuentra|encontrar)\s+(?:la\s+)?(?:compañ[ií]a|compania|empresa)\s+(?<code>.+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;
        var code = match.Groups["code"].Value.Trim(' ');
        if (code.Length is 0 or > 50) return null;

        return new RagChatIntent("query", null, null, null)
        {
            RelationCode = "COMPANY_APPLICATION",
            DirectionCode = "LEFT_TO_RIGHT",
            CatalogEntityType = RagChatEntityType.COMPANY,
            ListEntityOnly = true,
            CompanyQuery = code
        };
    }

    private static RagChatIntent? TryResolveTypoUserListFollowup(string question, RagChatContext? context)
    {
        var normalized = NormalizeText(question.Trim()).Trim('¿', '?', '¡', '!', '.');
        if (!Regex.IsMatch(normalized, @"^(?:busca|buscar)\s+(?:los\s+)?ususarios$", RegexOptions.CultureInvariant))
            return null;

        if (context is not { RelationCode: "APPLICATION_USER", DirectionCode: "LEFT_TO_RIGHT" } ||
            string.IsNullOrWhiteSpace(context.ApplicationQuery) ||
            !string.IsNullOrWhiteSpace(context.CompanyQuery) || context.ExpiresAtUtc <= DateTime.UtcNow)
        {
            return new RagChatIntent("query", null, null, null)
            {
                RelationCode = "APPLICATION_USER",
                DirectionCode = "LEFT_TO_RIGHT",
                NeedsClarification = true,
                ClarificationText = "¿De qué aplicación quieres consultar los usuarios?"
            };
        }

        return new RagChatIntent("query", null, null, null)
        {
            RelationCode = "APPLICATION_USER",
            DirectionCode = "LEFT_TO_RIGHT",
            SubjectQuery = context.SubjectQuery,
            ApplicationQuery = context.ApplicationQuery,
            ListEntityOnly = true,
            SourceEntityType = RagChatEntityType.APPLICATION,
            OutputEntityType = RagChatEntityType.USER
        };
    }

    private static IReadOnlyList<RagExplorerRow> FilterCatalogRows(
        RagChatIntent intent,
        IReadOnlyList<RagExplorerRow> rows)
    {
        if (intent.CatalogEntityType == RagChatEntityType.APPLICATION && !string.IsNullOrWhiteSpace(intent.ApplicationQuery))
        {
            var application = NormalizeText(intent.ApplicationQuery);
            return rows.Where(row =>
                    string.Equals(row.LeftCode, intent.ApplicationQuery, StringComparison.OrdinalIgnoreCase) ||
                    !string.IsNullOrWhiteSpace(row.LeftName) &&
                    string.Equals(NormalizeText(row.LeftName), application, StringComparison.Ordinal))
                .ToArray();
        }

        if (intent.CatalogEntityType != RagChatEntityType.COMPANY || string.IsNullOrWhiteSpace(intent.CompanyQuery))
            return rows;

        return rows.Where(row => string.Equals(row.LeftCode, intent.CompanyQuery, StringComparison.OrdinalIgnoreCase)).ToArray();
    }
    private static RagChatIntent? TryResolveRoleUserQuestion(string question)
    {
        var normalized = NormalizeText(question.Trim());
        if (!Regex.IsMatch(normalized, @"^¿?\s*(?:(?:el|la|del|de la)\s+)?(?:usuario|cuenta)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return null;
        var seed = new RagChatIntent("query", null, null, null)
        {
            RelationCode = "ROLE_USER",
            DirectionCode = "RIGHT_TO_LEFT"
        };
        return NormalizeRoleUserLookup(question, seed);
    }
    private static string? CanonicalizeApplicationQuery(string? application)
    {
        if (string.IsNullOrWhiteSpace(application)) return application;
        var normalized = NormalizeText(application).Trim();
        return normalized switch
        {
            "elfaro" or "el faro" or "e faro" or "faro" => "ELFARO",
            "revancha" or "revanncha" => "REVANNCHA",
            _ => application.Trim()
        };
    }

    private static RagChatIntent NormalizeEntityListing(string question, RagChatIntent intent)
    {
        if (intent.Intent != "query" || intent.ListEntityOnly) return intent;
        var normalizedQuestion = NormalizeText(question);
        if (!ContainsAny(normalizedQuestion, ["lista", "listar", "muestra", "mostrar", "trae", "traer", "dame"])
            || !ContainsAny(normalizedQuestion, ["todo", "toda", "todos", "todas"]))
            return intent;

        var entity = EntityName(intent.RelationCode, intent.DirectionCode, false);
        if (!QuestionMentionsEntity(normalizedQuestion, entity)) return intent;

        var normalized = intent;
        var listOnly = true;
        switch (intent.RelationCode)
        {
            case "COMPANY_APPLICATION":
                if (intent.DirectionCode == "LEFT_TO_RIGHT")
                    (normalized, listOnly) = ClearGenericFilter(intent, intent.CompanyQuery, entity, value => value with { CompanyQuery = null });
                else
                    (normalized, listOnly) = ClearGenericFilter(intent, intent.ApplicationQuery, entity, value => value with { ApplicationQuery = null });
                break;
            case "APPLICATION_SCREEN":
                if (intent.DirectionCode == "LEFT_TO_RIGHT")
                    (normalized, listOnly) = ClearGenericFilter(intent, intent.ApplicationQuery, entity, value => value with { ApplicationQuery = null });
                else
                    (normalized, listOnly) = ClearGenericFilter(intent, intent.SubjectQuery, entity, value => value with { SubjectQuery = null });
                break;
            case "SCREEN_ROLE":
            case "ROLE_USER":
            case "USER_DEVICE":
                (normalized, listOnly) = ClearGenericFilter(intent, intent.SubjectQuery, entity, value => value with { SubjectQuery = null });
                break;
            case "APPLICATION_USER":
                if (intent.DirectionCode == "LEFT_TO_RIGHT")
                    (normalized, listOnly) = ClearGenericFilter(intent, intent.ApplicationQuery, entity, value => value with { ApplicationQuery = null });
                else
                    (normalized, listOnly) = ClearGenericFilter(intent, intent.SubjectQuery, entity, value => value with { SubjectQuery = null });
                break;
            default:
                return intent;
        }

        return listOnly ? normalized with { ListEntityOnly = true } : intent;
    }

    private static (RagChatIntent Intent, bool CanList) ClearGenericFilter(
        RagChatIntent intent, string? filter, string entity, Func<RagChatIntent, RagChatIntent> clear)
    {
        if (filter is null) return (intent, true);
        var allowed = new HashSet<string>(["todo", "toda", "todos", "todas", "el", "la", "los", "las", "de", "activo", "activa", "activos", "activas", "active", "actives"]);
        foreach (var token in EntityTokens(entity)) allowed.Add(token);
        var tokens = NormalizeText(filter).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0 || tokens.Any(token => !allowed.Contains(token))) return (intent, false);
        return (clear(intent), true);
    }

    private static IEnumerable<string> EntityTokens(string entity) => RagChatCatalogLanguage.AliasesForName(entity);

    private static bool QuestionMentionsEntity(string normalizedQuestion, string entity) =>
        EntityTokens(entity).Any(token => normalizedQuestion.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(token, StringComparer.Ordinal));

    private static bool ContainsAny(string value, IEnumerable<string> tokens) =>
        tokens.Any(token => value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(token, StringComparer.Ordinal));

    private static string NormalizeText(string value)
    {
        var decomposed = value.Normalize(System.Text.NormalizationForm.FormD);
        var chars = decomposed.Where(character => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(character) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray();
        return new string(chars).ToLowerInvariant();
    }
    private static RagChatIntent? TryResolveApplicationCompaniesQuestion(string question)
    {
        var normalized = NormalizeText(question.Trim()).Trim('¿','?','!','.');
        var companies = RagChatCatalogLanguage.For(RagChatEntityType.COMPANY);
        var applications = RagChatCatalogLanguage.For(RagChatEntityType.APPLICATION);
        var companyAlias = string.Join("|", companies.SingularAliases.Concat(companies.PluralAliases).Select(Regex.Escape));
        var appAlias = string.Join("|", applications.SingularAliases.Select(Regex.Escape));
        var listingVerbs = string.Join("|", RagChatCatalogLanguage.ListingVerbs
            .OrderByDescending(verb => verb.Length).Select(Regex.Escape));
        var match = Regex.Match(normalized, $@"^(?:(?:{listingVerbs})\s+)?(?:(?:las|la)\s+)?(?:{companyAlias})\s+(?:de|en)\s+(?:(?:la|el)\s+)?(?:{appAlias})\s+(?<application>.+)$");
        if (!match.Success) return null;
        var application = match.Groups["application"].Value.Trim();
        if (application.Length is 0 or > 100) return null;
        return new("query", null, null, null)
        {
            RelationCode = "COMPANY_APPLICATION", DirectionCode = "RIGHT_TO_LEFT",
            ApplicationQuery = CanonicalizeApplicationQuery(application)
        };
    }

    private static string ApplicationScreenNoMatchText(RagChatIntent intent, IReadOnlyList<ScreenApplicationOption> activeApplications)
    {
        if (intent is { RelationCode: "APPLICATION_SCREEN", ApplicationQuery: not null })
        {
            if (activeApplications.Any(application =>
                    string.Equals(application.Code, intent.ApplicationQuery, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(application.Name, intent.ApplicationQuery, StringComparison.OrdinalIgnoreCase)))
                return "Esta aplicación no tiene pantallas asociadas.";

            return "No encontré una aplicación activa con ese nombre o código. Verifica el dato e inténtalo de nuevo.";
        }

        return "No encontré registros activos que coincidan con esa consulta.";
    }
    private static RagChatIntent? TryResolveCompanyApplicationsQuestion(string question)
    {
        var normalized = NormalizeText(question.Trim());
        var listingVerbs = string.Join("|", RagChatCatalogLanguage.ListingVerbs
            .OrderByDescending(verb => verb.Length).Select(Regex.Escape));
        var match = Regex.Match(normalized,
            $@"^¿?\s*(?:(?:{listingVerbs})\s+)?las?\s+aplicaciones\s+(?:de|para)\s+(?<company>.+?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;

        var company = match.Groups["company"].Value.Trim().TrimEnd('.', '?', '!');
        company = Regex.Replace(company, @"^(?:(?:la|el)\s+)?(?:compania|empresa)\s+", "", RegexOptions.CultureInvariant);
        if (company.Length is 0 or > 100) return null;

        return new RagChatIntent("query", null, null, null)
        {
            RelationCode = "COMPANY_APPLICATION",
            DirectionCode = "LEFT_TO_RIGHT",
            CompanyQuery = company
        };
    }

    private static RagChatIntent? TryResolveApplicationCatalogSearchQuestion(string question)
    {
        var normalized = NormalizeText(question.Trim());
        var listingVerbs = string.Join("|", RagChatCatalogLanguage.ListingVerbs
            .OrderByDescending(verb => verb.Length).Select(Regex.Escape));
        var match = Regex.Match(normalized,
            $@"^¿?\s*(?:(?:{listingVerbs})\s+)?(?:(?:la|una)\s+)?(?:aplicacion|app)\s+(?:(?:llamada|denominada)\s+)?(?:de\s+)?(?<application>.+?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;

        var application = match.Groups["application"].Value.Trim().TrimEnd('.', '?', '!');
        if (application.Length is 0 or > 100) return null;
        return new RagChatIntent("query", null, null, null)
        {
            RelationCode = "COMPANY_APPLICATION",
            DirectionCode = "RIGHT_TO_LEFT",
            CatalogEntityType = RagChatEntityType.APPLICATION,
            ApplicationQuery = CanonicalizeApplicationQuery(application),
            ListEntityOnly = true
        };
    }

    private static RagChatIntent? TryResolveApplicationUserListingQuestion(string question)
    {
        var normalized = NormalizeText(question.Trim());
        var listingVerbs = string.Join("|", RagChatCatalogLanguage.ListingVerbs
            .OrderByDescending(verb => verb.Length).Select(Regex.Escape));
        var match = Regex.Match(normalized,
            $@"^¿?\s*(?:(?:{listingVerbs})\s+)?(?:todos?\s+)?(?:los\s+)?usuarios?\s+(?:de|en)\s+(?:(?:la\s+)?(?:aplicacion|app)\s+)?(?<application>.+?)(?:\s+y\s+a\s+que\s+tienen\s+acceso)?[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;

        var application = match.Groups["application"].Value.Trim().TrimEnd('.', '?', '!');
        if (application.Length is 0 or > 100) return null;

        return new RagChatIntent("query", null, null, null)
        {
            RelationCode = "APPLICATION_USER",
            DirectionCode = "LEFT_TO_RIGHT",
            ApplicationQuery = CanonicalizeApplicationQuery(application),
            ListEntityOnly = true
        };
    }

    private static RagChatIntent? TryResolveRoleCatalogQuestion(string question)
    {
        var normalized = NormalizeText(question.Trim());
        var listingVerbs = string.Join("|", RagChatCatalogLanguage.ListingVerbs
            .OrderByDescending(verb => verb.Length).Select(Regex.Escape));
        var match = Regex.Match(normalized,
            $@"^¿?\s*(?:(?:{listingVerbs})\s+)?(?:los\s+)?roles?(?:\s+(?:disponibles|registrados|existentes)\s+(?:para|en)|\s+de)\s+(?:(?:la\s+)?(?:aplicacion|app)\s+)?(?<application>.+?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            match = Regex.Match(normalized,
                @"^¿?\s*(?:que\s+)?roles?\s+tiene\s+(?:(?:la\s+)?(?:aplicacion|app)\s+)?(?<application>[\p{L}\p{N}][\p{L}\p{N}\p{M} ._&'’()/-]{0,99}?)[?.!]*$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        if (!match.Success) return null;

        var application = match.Groups["application"].Value.Trim().TrimEnd('.', '?', '!');
        // An email in “roles de <email>” identifies a user, not an application
        // catalog filter. Leave that phrase to the ROLE_USER resolver below.
        if (ExplicitEmail.IsMatch(application)) return null;
        var canonicalApplication = CanonicalizeApplicationQuery(application) ?? application;
        if (application.Length is 0 or > 100) return null;

        return new RagChatIntent("query", null, null, null)
        {
            RelationCode = "ROLE_DESCRIPTION",
            DirectionCode = "LEFT_TO_RIGHT",
            ApplicationQuery = canonicalApplication
        };
    }

    private static RagChatIntent? TryResolveRoleScreensQuestion(string question)
    {
        var normalized = question.Trim();
        var match = Regex.Match(normalized,
            @"^¿?\s*a\s+(?:que|qué)\s+pantallas\s+tiene\s+acceso\s+(?:(?:con\s+)?(?:el\s+)?rol)\s+(?<role>.+?)(?:\s+en\s+(?:(?:la\s+)?(?:aplicacion|aplicación|app)\s+)?(?<application>[\p{L}\p{N}][\p{L}\p{N}\p{M} ._&'’()/-]{0,99}?))?[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            match = Regex.Match(normalized,
                @"^¿?\s*(?:el\s+)?rol\s+(?<role>.+?)\s+a\s+(?:que|qué)\s+pantallas\s+tiene\s+acceso(?:\s+en\s+(?:(?:la\s+)?(?:aplicacion|aplicación|app)\s+)?(?<application>[\p{L}\p{N}][\p{L}\p{N}\p{M} ._&'’()/-]{0,99}?))?[?.!]*$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        if (!match.Success) return null;

        var role = match.Groups["role"].Value.Trim().TrimEnd('.', '?', '!');
        string? application = match.Groups["application"].Success
            ? CanonicalizeApplicationQuery(match.Groups["application"].Value).ToUpperInvariant()
            : null;
        var description = Regex.Match(role, @"^(?<name>.+?)\s*[·-]\s*descripci[oó]n:\s*(?<detail>.+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (description.Success)
        {
            role = description.Groups["name"].Value.Trim();
            application ??= ExtractExplicitApplicationMention(description.Groups["detail"].Value);
        }
        if (role.Length is 0 or > 100) return null;
        return new RagChatIntent("query", null, role, null)
        {
            RelationCode = "SCREEN_ROLE", DirectionCode = "RIGHT_TO_LEFT", ApplicationQuery = application,
            OutputEntityType = RagChatEntityType.SCREEN, SourceEntityType = RagChatEntityType.ROLE
        };
    }

    private static RagChatIntent? TryResolveNamedRoleScreensQuestion(string question)
    {
        var listingVerbs = string.Join("|", RagChatCatalogLanguage.ListingVerbs
            .OrderByDescending(verb => verb.Length)
            .Select(verb => string.Concat(verb.Select(character => character switch
            {
                'a' => "[aá]", 'e' => "[eé]", 'i' => "[ií]", 'o' => "[oó]", 'u' => "[uú]",
                ' ' => @"\s+", _ => Regex.Escape(character.ToString())
            }))));
        var match = Regex.Match(question.Trim(),
            $@"^¿?\s*(?:{listingVerbs})\s+(?:las\s+)?pantallas\s+(?:del|de\s+el)\s+rol\s+(?<role>[\p{{L}}\p{{N}}][\p{{L}}\p{{N}}\p{{M}} ._&'’()/-]{{0,149}}?)[?.!,;:]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;

        var roleLabel = match.Groups["role"].Value.Trim().TrimEnd('.', '?', '!', ',', ';', ':');
        if (roleLabel.Length is 0 or > 150) return null;

        // Catalog result labels use ROLE-APPLICATION to distinguish identical
        // role codes across applications. Keep arbitrary codes dynamic.
        var role = roleLabel;
        string? application = null;
        var suffix = Regex.Match(roleLabel, @"^(?<role>.+)-(?<application>[\p{L}\p{N}_]+)$",
            RegexOptions.CultureInvariant);
        if (suffix.Success && suffix.Groups["role"].Value.Length is > 0 and <= 100)
        {
            role = suffix.Groups["role"].Value.Trim();
            application = CanonicalizeApplicationQuery(suffix.Groups["application"].Value);
        }

        return new RagChatIntent("query", null, role, null)
        {
            RelationCode = "SCREEN_ROLE", DirectionCode = "RIGHT_TO_LEFT",
            ApplicationQuery = application,
            OutputEntityType = RagChatEntityType.SCREEN,
            SourceEntityType = RagChatEntityType.ROLE
        };
    }
    private static RagChatIntent? TryResolveScreenRolesQuestion(string question)
    {
        var listingVerbs = string.Join("|", RagChatCatalogLanguage.ListingVerbs
            .OrderByDescending(verb => verb.Length)
            .Select(verb => string.Concat(verb.Select(character => character switch
            {
                'a' => "[aá]", 'e' => "[eé]", 'i' => "[ií]", 'o' => "[oó]", 'u' => "[uú]",
                ' ' => @"\s+", _ => Regex.Escape(character.ToString())
            }))));
        var match = Regex.Match(question.Trim(),
            $@"^¿?\s*(?:(?:que|qué|cuales\s+son|cuáles\s+son|{listingVerbs})\s+)?(?:los\s+)?roles?\s+(?:(?:que\s+)?dan\s+acceso\s+a\s+(?:(?:la\s+)?pantalla\s+)?|asociados?\s+a\s+(?:la\s+)?pantalla\s+|de\s+(?:la\s+)?pantalla\s+|de\s+)(?<screen>.+?)(?:\s+en\s+(?:(?:la\s+)?(?:aplicacion|aplicación|app)\s+)?(?<application>.+?))?[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;

        var screen = Regex.Replace(match.Groups["screen"].Value.Trim().TrimEnd('.', '?', '!'),
            @"\s+(?:que\s+tenemos|tenemos|disponibles?|registrad[oa]s?|activ[oa]s?)$", string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Trim();
        var normalizedScreen = NormalizeText(screen);
        if (screen.Contains('@') || Regex.IsMatch(normalizedScreen,
            @"^(?:(?:el|del|la|de la|l)\s+)?(?:usuarios?|cuentas?|aplicacion|app|dispositivos?|companias?|empresas?|roles?|pantallas?|vistas?)\b",
            RegexOptions.CultureInvariant)) return null;
        var application = match.Groups["application"].Success
            ? match.Groups["application"].Value.Trim().TrimEnd('.', '?', '!')
            : null;
        if (screen.Length is 0 or > 100 || application?.Length > 100) return null;
        var screenQuery = RagChatCatalogLanguage.CanonicalizeIdentifierToken(screen);

        return new RagChatIntent("query", null, screenQuery, null)
        {
            RelationCode = "SCREEN_ROLE", DirectionCode = "LEFT_TO_RIGHT",
            ApplicationQuery = application is null ? null : CanonicalizeApplicationQuery(application),
            OutputEntityType = RagChatEntityType.ROLE, SourceEntityType = RagChatEntityType.SCREEN
        };
    }    private static RagChatIntent? TryResolveScreenApplicationQuestion(string question, RagChatContext? context)
    {
        var match = Regex.Match(NormalizeText(question.Trim()),
            @"^¿?\s*a\s+que\s+aplicacion\s+pertenece\s+(?:(?:la|esta|esa)\s+)?(?:pantalla\s+)?(?<screen>.+?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;
        var screen = match.Groups["screen"].Value.Trim().TrimEnd('.', '?', '!');
        if (Regex.IsMatch(NormalizeText(screen), @"^(?:pantalla|esta pantalla|esa pantalla|la pantalla)$", RegexOptions.CultureInvariant))
        {
            if (context is null || context.ExpiresAtUtc <= DateTime.UtcNow ||
                string.IsNullOrWhiteSpace(context.SubjectQuery) ||
                context.RelationCode is not ("SCREEN_ROLE" or "APPLICATION_SCREEN") ||
                context.RelationCode == "SCREEN_ROLE" && context.DirectionCode != "LEFT_TO_RIGHT" ||
                context.RelationCode == "APPLICATION_SCREEN" && context.DirectionCode != "RIGHT_TO_LEFT")
                return null;
            screen = context.SubjectQuery;
        }
        if (screen.Length is 0 or > 150) return null;
        return new RagChatIntent("query", null, screen, null)
        {
            RelationCode = "APPLICATION_SCREEN", DirectionCode = "RIGHT_TO_LEFT",
            OutputEntityType = RagChatEntityType.APPLICATION, SourceEntityType = RagChatEntityType.SCREEN
        };
    }

    private static RagChatIntent? TryResolveGrantedRoleScreensQuestion(string question)
    {
        var normalized = NormalizeText(question.Trim());
        var match = Regex.Match(normalized,
            @"^¿?\s*que\s+pantallas\s+concede\s+(?<role>.+?)\s+en\s+(?:(?:la\s+)?(?:aplicacion|app)\s+)?(?<application>.+?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;
        var role = match.Groups["role"].Value.Trim();
        var application = match.Groups["application"].Value.Trim().TrimEnd('.', '?', '!');
        if (role.Length is 0 or > 150 || application.Length is 0 or > 100) return null;
        if (Regex.IsMatch(NormalizeText(role), @"^(?:este|ese|el)\s+rol$", RegexOptions.CultureInvariant) ||
            Regex.IsMatch(NormalizeText(application), @"^(?:esta|esa|la)\s+aplicacion$", RegexOptions.CultureInvariant)) return null;
        var description = Regex.Match(role, @"^(?<name>.+?)\s*[·-]\s*descripci[oó]n:\s*(?<detail>.+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (description.Success) role = description.Groups["name"].Value.Trim();
        var suffix = Regex.Match(role, @"-(?<app>[\p{L}\p{N}_]+)$", RegexOptions.CultureInvariant);
        if (suffix.Success && Regex.Replace(NormalizeText(suffix.Groups["app"].Value), @"[^\p{L}\p{N}]", "").Equals(Regex.Replace(NormalizeText(application), @"[^\p{L}\p{N}]", ""), StringComparison.OrdinalIgnoreCase))
            role = role[..suffix.Index].Trim();
        if (role.Length is 0 or > 100) return null;
        return new RagChatIntent("query", null, role, null)
        {
            RelationCode = "SCREEN_ROLE", DirectionCode = "RIGHT_TO_LEFT", ApplicationQuery = CanonicalizeApplicationQuery(application),
            OutputEntityType = RagChatEntityType.SCREEN, SourceEntityType = RagChatEntityType.ROLE
        };
    }

    private static RagChatIntent? TryResolveRoleScreenContextQuestion(string question, RagChatContext? context)
    {
        if (context is null || context.ExpiresAtUtc <= DateTime.UtcNow ||
            string.IsNullOrWhiteSpace(context.SubjectQuery) || string.IsNullOrWhiteSpace(context.ApplicationQuery)) return null;
        var normalized = NormalizeText(question.Trim());
        if (!Regex.IsMatch(normalized,
            @"^¿?\s*que\s+pantallas\s+(?:concede|da|otorga|tiene\s+acceso)\s+(?:este|ese|el)\s+rol\s+en\s+(?:esta|esa|la)\s+aplicacion[?.!]*$",
            RegexOptions.CultureInvariant)) return null;
        if (context.RelationCode is not ("ROLE_USER" or "SCREEN_ROLE" or "ROLE_DESCRIPTION" or "APPLICATION_ROLE")) return null;
        return new RagChatIntent("query", null, context.SubjectQuery, null)
        {
            RelationCode = "SCREEN_ROLE", DirectionCode = "RIGHT_TO_LEFT",
            ApplicationQuery = context.ApplicationQuery,
            OutputEntityType = RagChatEntityType.SCREEN,
            SourceEntityType = RagChatEntityType.ROLE
        };
    }

    private static RagChatIntent? TryResolveSelectedUserRoleFollowup(string question, RagChatContext? context)
    {
        if (context is null || context.ExpiresAtUtc <= DateTime.UtcNow || context.RelationCode != "APPLICATION_USER" ||
            context.DirectionCode != "RIGHT_TO_LEFT" || string.IsNullOrWhiteSpace(context.ApplicationQuery)) return null;
        var normalized = NormalizeText(question.Trim());
        if (!Regex.IsMatch(normalized, @"^roles?[?.!]*$", RegexOptions.CultureInvariant) ||
            string.IsNullOrWhiteSpace(context.SubjectQuery)) return null;
        return new RagChatIntent("query", null, context.SubjectQuery, null)
        {
            RelationCode = "ROLE_USER", DirectionCode = "RIGHT_TO_LEFT",
            ApplicationQuery = context.ApplicationQuery,
            OutputEntityType = RagChatEntityType.ROLE, SourceEntityType = RagChatEntityType.USER
        };
    }

    private static RagChatIntent? TryResolveSelectedUserRoleQuestion(string question)
    {
        var match = Regex.Match(NormalizeText(question.Trim()),
            @"^¿?\s*(?:dame|dime|muestra|muestrame|trae|traeme)?\s*(?:(?:los|las)\s+)?roles?\s+de\s+(?<user>.+?)\s+en\s+(?:(?:la\s+)?(?:aplicacion|app)\s+)?(?<application>.+?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;
        var user = match.Groups["user"].Value.Trim();
        var application = match.Groups["application"].Value.Trim().TrimEnd('.', '?', '!');
        var email = ExplicitEmail.Match(user);
        if (email.Success) user = email.Value;
        else
        {
            var parenthetical = Regex.Match(user, @"\((?<username>[^()]*)\)\s*$", RegexOptions.CultureInvariant);
            if (parenthetical.Success) user = parenthetical.Groups["username"].Value.Trim();
            else if (!Regex.IsMatch(user, @"^[\p{L}\p{N}._@+-]{1,100}$", RegexOptions.CultureInvariant) ||
                !(user.Contains('@') || user.Contains('.'))) return null;
        }
        if (user.Length is 0 or > 100 || application.Length is 0 or > 100) return null;
        return new RagChatIntent("query", null, user, null)
        {
            RelationCode = "ROLE_USER", DirectionCode = "RIGHT_TO_LEFT", ApplicationQuery = CanonicalizeApplicationQuery(application),
            OutputEntityType = RagChatEntityType.ROLE, SourceEntityType = RagChatEntityType.USER
        };
    }

    private static RagChatIntent? TryResolveAllCompanyApplicationsQuestion(string question)
    {
        var match = Regex.Match(NormalizeText(question.Trim()),
            @"^¿?\s*todas?\s+las?\s+aplicaciones\s+habilitadas\s+para\s+(?<company>.+?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;
        var company = match.Groups["company"].Value.Trim().TrimEnd('.', '?', '!');
        if (company.Length is 0 or > 150) return null;
        return new RagChatIntent("query", null, null, null)
        { RelationCode = "COMPANY_APPLICATION", DirectionCode = "LEFT_TO_RIGHT", CompanyQuery = company };
    }

    private static RagChatIntent? TryResolveEnabledApplicationUsersQuestion(string question)
    {
        var selectedApplicationMatch = Regex.Match(question.Trim(),
            @"^¿?\s*(?:qué|que)\s+usuarios?\s+están\s+habilitados?\s+en\s+(?:esta|esa)\s+(?:aplicación|aplicacion|app)\s+(?<application>.+?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (selectedApplicationMatch.Success)
        {
            var selectedApplication = selectedApplicationMatch.Groups["application"].Value.Trim().TrimEnd('.', '?', '!');
            if (selectedApplication.Length is 0 or > 100) return null;
            return new RagChatIntent("query", null, null, null)
            {
                RelationCode = "APPLICATION_USER", DirectionCode = "LEFT_TO_RIGHT",
                ApplicationQuery = CanonicalizeApplicationQuery(selectedApplication), ListEntityOnly = true
            };
        }

        var match = Regex.Match(NormalizeText(question.Trim()),
            @"^¿?\s*que\s+usuarios?\s+estan\s+habilitados?\s+en\s+(?:(?:la\s+)?(?:aplicacion|app)\s+)?(?<application>.+?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;
        var application = match.Groups["application"].Value.Trim().TrimEnd('.', '?', '!');
        if (application.Length is 0 or > 100 || Regex.IsMatch(NormalizeText(application), @"^(?:esta|actual|seleccionada)\s+(?:aplicacion|app)$", RegexOptions.CultureInvariant)) return null;
        return new RagChatIntent("query", null, null, null)
        {
            RelationCode = "APPLICATION_USER", DirectionCode = "LEFT_TO_RIGHT",
            ApplicationQuery = CanonicalizeApplicationQuery(application), ListEntityOnly = true
        };
    }
    private static RagChatIntent? TryResolveNamedApplicationScreenQuestion(string question)
    {
        var normalized = NormalizeText(question.Trim());
        var listingVerbs = string.Join("|", RagChatCatalogLanguage.ListingVerbs
            .OrderByDescending(verb => verb.Length).Select(Regex.Escape));
        var match = Regex.Match(normalized,
            $@"^¿?\s*(?:(?:{listingVerbs})\s+)?(?:(?:la|una)\s+)?(?:pantalla|vista)\s+(?<screen>.+?)\s+en\s+(?:(?:la\s+)?(?:aplicacion|app)\s+)?(?<application>.+?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;

        var screen = match.Groups["screen"].Value.Trim().TrimEnd('.', '?', '!');
        var application = match.Groups["application"].Value.Trim().TrimEnd('.', '?', '!');
        if (screen.Length is 0 or > 100 || application.Length is 0 or > 100) return null;

        return new RagChatIntent("query", null, null, null)
        {
            RelationCode = "APPLICATION_SCREEN",
            DirectionCode = "LEFT_TO_RIGHT",
            SubjectQuery = screen,
            ApplicationQuery = CanonicalizeApplicationQuery(application),
            OutputEntityType = RagChatEntityType.SCREEN,
            SourceEntityType = RagChatEntityType.APPLICATION
        };
    }

    private static RagChatIntent? TryResolveApplicationScreensQuestion(string question)
    {
        // Capture the application name from the request instead of maintaining a code list.
        // The catalog lookup decides whether the application is active and whether it has screens.
        var match = Regex.Match(question.Trim(),
            @"^¿?\s*(?:(?:busca(?:r|me)?|muestra|muestrame|mu[eé]strame|dame|dime|lista|listame|l[ií]stame|trae|traeme|traime|tr[aá]eme)\s+)?(?:(?:las\s+)?pantallas\s+de|qu[eé]\s+pantallas\s+tiene)\s+(?:(?:la\s+)?aplicaci[oó]n\s+(?<explicitApplication>[\p{L}\p{N}][\p{L}\p{N}\p{M} ._&'’()/-]{0,99}?)|(?<application>(?![\p{L}\p{N}_-]+\s+en\s+)[\p{L}\p{N}][\p{L}\p{N}\p{M} ._&'’()/-]{0,99}?))(?<access>\s+a\s+las\s+(?:cuales|que|qu[eé])\s+tiene\s+acceso)?[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;
        var applicationName = match.Groups["explicitApplication"].Success
            ? match.Groups["explicitApplication"].Value.Trim().TrimEnd('.', '?', '!')
            : match.Groups["application"].Value.Trim().TrimEnd('.', '?', '!');
        var application = CanonicalizeApplicationQuery(applicationName);
        var asksForAccess = match.Groups["access"].Success;
        return new RagChatIntent("query", null, null, null)
        {
            RelationCode = asksForAccess ? "USER_VISIBLE_SCREENS" : "APPLICATION_SCREEN",
            DirectionCode = "LEFT_TO_RIGHT", ApplicationQuery = application?.ToUpperInvariant(),
            OutputEntityType = RagChatEntityType.SCREEN, SourceEntityType = RagChatEntityType.APPLICATION,
            NeedsClarification = asksForAccess
        };
    }
    private static RagChatIntent? TryResolveUserContactQuestion(string question)
    {
        var normalized = NormalizeText(question.Trim());
        var match = Regex.Match(normalized,
            @"^\s*(?:(?:dame|muestrame|muestra|indica(?:me)?|dime)\s+)?(?:(?:el|la)\s+)?(?<field>telefono|celular|numero telefonico|email|correo(?: electronico)?)\s+(?:del usuario|de la cuenta|del|de)\s+(?<subject>.+?)\s*[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;

        var subject = match.Groups["subject"].Value.Trim().TrimEnd('.', '?', '!');
        if (subject.Length is 0 or > 100) return null;
        if (Regex.IsMatch(NormalizeText(subject), @"^(?:(?:los|las|todos|todas|cada)\s+)?(?:usuarios?|cuentas?)(?:\s|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return null;

        var field = match.Groups["field"].Value;
        var relation = field is "telefono" or "celular" or "numero telefonico" ? "USER_PHONE" : "USER_EMAIL";
        return new RagChatIntent("query", null, subject, null)
        {
            RelationCode = relation,
            DirectionCode = "LEFT_TO_RIGHT"
        };
    }

    private static RagChatIntent? TryResolveRoleDescriptionQuestion(string question)
    {
        var normalized = NormalizeText(question.Trim());
        if (!normalized.Contains("descripcion", StringComparison.Ordinal) ||
            !System.Text.RegularExpressions.Regex.IsMatch(normalized, @"\brol\b")) return null;

        // Use normalization only for recognition. The role name is a catalog
        // value and must retain the spelling/casing supplied by the caller.
        var roleMatch = System.Text.RegularExpressions.Regex.Match(question.Trim(),
            @"\brol\s+(?<role>.+)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (!roleMatch.Success) return null;

        var role = roleMatch.Groups["role"].Value.Trim().TrimEnd('.', '?', '!');
        if (role.Length is 0 or > 100) return null;

        string? application = null;
        var applicationMatch = System.Text.RegularExpressions.Regex.Match(role,
            @"\s+en\s+(?:la\s+)?aplicaci[oó]n\s+(?<application>.+)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (!applicationMatch.Success)
        {
            applicationMatch = System.Text.RegularExpressions.Regex.Match(role,
                @"\s+en\s+(?<application>[\p{L}\p{N}][\p{L}\p{N}\p{M} ._&'’()/-]{0,99}?)[?.!]*$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        }
        if (applicationMatch.Success)
        {
            application = CanonicalizeApplicationQuery(applicationMatch.Groups["application"].Value.Trim().TrimEnd('.', '?', '!'));
            role = role[..applicationMatch.Index].Trim();
        }

        if (role.Length is 0 or > 100) return null;
        return new RagChatIntent("query", null, role, null)
        {
            RelationCode = "ROLE_DESCRIPTION",
            DirectionCode = "LEFT_TO_RIGHT",
            ApplicationQuery = application
        };
    }

    private static RagChatIntent? TryFollowUp(string question, RagChatContext? context)
    {
        if (context is null || context.ExpiresAtUtc <= DateTime.UtcNow) return null;
        if (RagChatCatalogLanguage.Parse(question) is { IsExplicit: true }) return null;
        var term = question.Trim().TrimEnd('.', '?', '!').Trim();
        var lower = term.ToLowerInvariant();
        if (IsAllContinuation(lower))
        {
            return new RagChatIntent("query", null, context.SubjectQuery, null)
            {
                RelationCode = context.RelationCode ?? "NONE", DirectionCode = context.DirectionCode ?? "LEFT_TO_RIGHT",
                CompanyQuery = context.CompanyQuery, ApplicationQuery = context.ApplicationQuery, ListEntityOnly = false
            };
        }
        var next = lower switch
        {
            "roles" => "ROLE_USER",
            "aplicaciones" or "apps" => context.RelationCode == "COMPANY_APPLICATION" ? "COMPANY_APPLICATION" : "APPLICATION_USER",
            "pantallas" => context.SubjectQuery is not null ? "USER_VISIBLE_SCREENS" : "APPLICATION_SCREEN",
            "dispositivos" => "USER_DEVICE",
            "usuarios" => "APPLICATION_USER",
            _ => null
        };
        if (next is not null)
        {
            var direction = lower switch { "roles" => "RIGHT_TO_LEFT", "dispositivos" => "LEFT_TO_RIGHT", "pantallas" => context.SubjectQuery is not null ? "LEFT_TO_RIGHT" : context.DirectionCode ?? "LEFT_TO_RIGHT", _ => context.DirectionCode ?? "LEFT_TO_RIGHT" };
            return new RagChatIntent("query", null, context.SubjectQuery, null)
            {
                RelationCode = next, DirectionCode = direction, CompanyQuery = context.CompanyQuery,
                ApplicationQuery = context.ApplicationQuery, ListEntityOnly = false
            };
        }
        // Un alias de catálogo sin seguimiento aprobado no es un nombre seleccionado.
        if (RagChatCatalogLanguage.Parse(question) is not null) return null;
        if (context.RelationCode == "USER_VISIBLE_SCREENS" && string.IsNullOrWhiteSpace(context.SubjectQuery) &&
            term.Length <= 100 && System.Text.RegularExpressions.Regex.IsMatch(term, @"^[\p{L}\p{N}][\p{L}\p{N}._@+-]*$"))
        {
            return new RagChatIntent("query", null, term, null)
            {
                RelationCode = "USER_VISIBLE_SCREENS",
                ApplicationQuery = context.ApplicationQuery
            };
        }

        // A short name token can refine an active named-user lookup. Keep the
        // structured relation and all saved filters; clipboard selections are
        // client-side writing shortcuts and are not part of this request.
        if (context.RelationCode == "APPLICATION_USER" &&
            context.DirectionCode is ("LEFT_TO_RIGHT" or "RIGHT_TO_LEFT") &&
            !string.IsNullOrWhiteSpace(context.SubjectQuery) &&
            !context.SubjectQuery.Contains('@') &&
            term.Length is > 0 and <= 100 && !question.Contains('?') && !question.Contains('\n') &&
            Regex.IsMatch(term, @"^[\p{L}\p{M}][\p{L}\p{M}'’\-]*$", RegexOptions.CultureInvariant))
        {
            var subjectParts = context.SubjectQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var subject = subjectParts.Any(part => string.Equals(part, term, StringComparison.OrdinalIgnoreCase))
                ? context.SubjectQuery
                : $"{context.SubjectQuery.Trim()} {term}";
            if (subject.Length <= 100)
            {
                return new RagChatIntent("query", null, subject, null)
                {
                    RelationCode = context.RelationCode,
                    DirectionCode = context.DirectionCode,
                    CompanyQuery = context.CompanyQuery,
                    ApplicationQuery = context.ApplicationQuery,
                    SourceEntityType = context.DirectionCode == "LEFT_TO_RIGHT" ? RagChatEntityType.APPLICATION : RagChatEntityType.USER,
                    OutputEntityType = context.DirectionCode == "LEFT_TO_RIGHT" ? RagChatEntityType.USER : RagChatEntityType.APPLICATION,
                    ListEntityOnly = false
                };
            }
        }

        if (!context.ListEntityOnly || term.Length is 0 or > 100 || question.Contains('?') || question.Contains('\n')) return null;
        var selected = new RagChatIntent("query", null, context.SubjectQuery, null)
        {
            RelationCode = context.RelationCode ?? "NONE", DirectionCode = context.DirectionCode ?? "LEFT_TO_RIGHT",
            CompanyQuery = context.CompanyQuery, ApplicationQuery = context.ApplicationQuery, ListEntityOnly = false
        };
        var leftSelected = selected.DirectionCode == "LEFT_TO_RIGHT";
        switch (selected.RelationCode)
        {
            case "COMPANY_APPLICATION": if (leftSelected) selected = selected with { CompanyQuery = term }; else selected = selected with { ApplicationQuery = term }; break;
            case "APPLICATION_SCREEN": if (leftSelected) selected = selected with { ApplicationQuery = term }; else selected = selected with { SubjectQuery = term }; break;
            case "SCREEN_ROLE": selected = selected with { SubjectQuery = term }; break;
            case "ROLE_USER": selected = selected with { SubjectQuery = term }; break;
            case "APPLICATION_USER": if (leftSelected) selected = selected with { ApplicationQuery = term }; else selected = selected with { SubjectQuery = term }; break;
            case "USER_DEVICE": selected = selected with { SubjectQuery = term }; break;
            default: return null;
        }
        return selected;
    }

    private static RagChatIntent? TryResolveUnscopedAll(string question, RagChatContext? context)
    {
        if (context is not null || !IsAllContinuation(question.Trim().TrimEnd('.', '?', '!').Trim().ToLowerInvariant())) return null;
        return new RagChatIntent("query", null, null, null)
        {
            RelationCode = "NONE", DirectionCode = "LEFT_TO_RIGHT", NeedsClarification = true
        };
    }

    private static bool IsAllContinuation(string term) => term is "todo" or "toda" or "todos" or "todas";

    private static bool IsBareContextContinuation(string question) =>
        Regex.IsMatch(question.Trim(), @"^[\p{L}\p{N}][\p{L}\p{N}._@+-]{0,99}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool IsContextualAssistantIntent(string intent) => intent is "clarify" or "COMPANY_APPLICATION" or
        "APPLICATION_SCREEN" or "SCREEN_ROLE" or "ROLE_USER" or "APPLICATION_USER" or "USER_DEVICE" or "USER_VISIBLE_SCREENS" or
        "ROLE_DESCRIPTION" or "USER_EMAIL" or "USER_PHONE";

    private static string Clarification(RagChatIntent i)
    {
        if (!string.IsNullOrWhiteSpace(i.LocalMessage)) return i.LocalMessage;
        if (IsSafeClarification(i.ClarificationText)) return i.ClarificationText!.Trim();
        if (i.RelationCode == "USER_VISIBLE_SCREENS" && string.IsNullOrWhiteSpace(i.SubjectQuery))
            return string.IsNullOrWhiteSpace(i.ApplicationQuery)
                ? "¿De qué usuario quieres consultar las pantallas a las que tiene acceso? Indica su nombre de usuario o correo."
                : $"¿De qué usuario quieres consultar las pantallas a las que tiene acceso en {i.ApplicationQuery}? Indica su nombre de usuario o correo.";

        return i.RelationCode=="NONE"?"¿Qué relación quieres consultar: compañías y aplicaciones, aplicaciones y pantallas, pantallas y roles, roles y usuarios, aplicaciones y usuarios, o usuarios y dispositivos?":"Indica el nombre de la compañía, aplicación, pantalla, rol, usuario o dispositivo que quieres consultar.";
    }

    private static bool IsSafeClarification(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 300 &&
        Regex.IsMatch(value.Trim(), @"^¿[^?\r\n]{1,250}\?$") &&
        !Regex.IsMatch(value, @"https?://|www\.|\b(?:hay|existen|encontr[eé]|son)\s+\d+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private const string AccountClarificationHeading = "Encontré varias cuentas que coinciden. Indica el nombre de usuario:";

    private static string? FindHomonyms(RagChatIntent intent, IReadOnlyList<RagExplorerRow> rows)
    {
        if (string.IsNullOrWhiteSpace(intent.SubjectQuery) || rows.Count == 0 || intent.RelationCode is not ("ROLE_USER" or "APPLICATION_USER" or "USER_DEVICE" or "USER_VISIBLE_SCREENS" or "USER_EMAIL" or "USER_PHONE")) return null;
        var userIsExplicitOrigin = intent.SourceEntityType == RagChatEntityType.USER ||
            intent.RelationCode == "APPLICATION_USER" && intent.DirectionCode == "LEFT_TO_RIGHT" &&
                intent.SourceEntityType == RagChatEntityType.APPLICATION && !string.IsNullOrWhiteSpace(intent.SubjectQuery) ||
            intent.SourceEntityType is null && (intent.RelationCode switch
            {
                "ROLE_USER" or "APPLICATION_USER" => intent.DirectionCode == "RIGHT_TO_LEFT",
                "USER_DEVICE" or "USER_VISIBLE_SCREENS" => intent.DirectionCode == "LEFT_TO_RIGHT",
                "USER_EMAIL" or "USER_PHONE" => true,
                _ => false
            });
        if (!userIsExplicitOrigin) return null;
        // Chat_ExploreAccess keeps a stable column layout per relation;
        // direction changes filters, not which side contains the user.
        var userOnRight = IsUserOnRight(intent);
        var users = rows.Select(row => userOnRight
                ? (Name: row.RightName, UserName: row.RightCode, Identity: row.RightIdentity)
                : (Name: row.LeftName, UserName: row.LeftCode, Identity: row.LeftIdentity))
            .Where(user => !string.IsNullOrWhiteSpace(user.UserName))
            .DistinctBy(user => string.IsNullOrWhiteSpace(user.Identity) ? user.UserName : user.Identity,
                StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return users.Length > 1
            ? AccountClarificationHeading + Environment.NewLine + string.Join(Environment.NewLine, users.Select(user =>
                string.IsNullOrWhiteSpace(user.Name) || user.Name.Equals(user.UserName, StringComparison.OrdinalIgnoreCase)
                    ? $"• {user.UserName}"
                    : $"• {user.UserName} ({user.Name})"))
            : null;
    }

    private static RagChatPresentation? TryBuildRoleHomonymClarification(
        RagChatIntent roleIntent,
        IReadOnlyList<RagExplorerRow> matchingUsers)
    {
        if (roleIntent is not { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT",
                SourceEntityType: RagChatEntityType.USER, SubjectQuery: not null, ApplicationQuery: not null } ||
            matchingUsers.Count == 0)
            return null;

        var userLookup = new RagChatIntent("query", null, roleIntent.SubjectQuery, null)
        {
            RelationCode = "APPLICATION_USER",
            DirectionCode = "LEFT_TO_RIGHT",
            ApplicationQuery = roleIntent.ApplicationQuery,
            SourceEntityType = RagChatEntityType.USER,
            OutputEntityType = RagChatEntityType.APPLICATION
        };
        return FindHomonyms(userLookup, matchingUsers) is null
            ? null
            : BuildHomonymClarificationPresentation(userLookup, matchingUsers);
    }
    private async Task<RagChatPresentation?> TryBuildRoleHomonymClarificationAsync(
        Guid userId,
        Guid appId,
        RagChatIntent roleIntent,
        IReadOnlyList<RagExplorerRow> matchingUsers,
        CancellationToken ct)
    {
        if (roleIntent is not { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT",
                SourceEntityType: RagChatEntityType.USER, SubjectQuery: not null, ApplicationQuery: not null } ||
            matchingUsers.Count == 0)
            return null;

        var userLookup = new RagChatIntent("query", null, roleIntent.SubjectQuery, null)
        {
            RelationCode = "APPLICATION_USER",
            DirectionCode = "LEFT_TO_RIGHT",
            ApplicationQuery = roleIntent.ApplicationQuery,
            SourceEntityType = RagChatEntityType.USER,
            OutputEntityType = RagChatEntityType.APPLICATION
        };
        if (FindHomonyms(userLookup, matchingUsers) is null) return null;
        return await BuildUserHomonymClarificationAsync(userId, appId, userLookup, matchingUsers, ct);
    }

    private async Task<RagChatPresentation> BuildUserHomonymClarificationAsync(
        Guid userId,
        Guid appId,
        RagChatIntent intent,
        IReadOnlyList<RagExplorerRow> rows,
        CancellationToken ct)
    {
        var userOnRight = IsUserOnRight(intent);
        var userNames = rows.Select(row => userOnRight ? row.RightCode : row.LeftCode)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (userNames.Length < 2)
            return BuildHomonymClarificationPresentation(intent, rows);

        // Reuse the existing authorized read-only USER_EMAIL relation to map
        // matched usernames to their canonical email addresses. Preserve the
        // original row identities and IDs in the selectable payload.
        var emailByUserName = await ResolveHomonymEmailsAsync(
            userNames,
            (emailLookup, token) => _repository.ExploreAsync(userId, appId, emailLookup, token),
            ct);

        return BuildHomonymClarificationPresentation(intent, rows, emailByUserName);
    }

    private static async Task<IReadOnlyDictionary<string, string>> ResolveHomonymEmailsAsync(
        IEnumerable<string?> userNames,
        Func<RagChatIntent, CancellationToken, Task<IReadOnlyList<RagExplorerRow>>> lookup,
        CancellationToken ct)
    {
        var emailByUserName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var userName in userNames.Where(value => !string.IsNullOrWhiteSpace(value))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var emailRows = await lookup(BuildHomonymEmailLookup(userName!), ct);
            var email = emailRows
                .Where(row => string.Equals(row.LeftCode, userName, StringComparison.OrdinalIgnoreCase) &&
                    IsValidSelectableEmail(row.Detail ?? string.Empty))
                .Select(row => row.Detail!.Trim())
                .FirstOrDefault();
            if (email is not null) emailByUserName[userName!] = email;
        }
        return emailByUserName;
    }

    private static RagChatIntent BuildHomonymEmailLookup(string userName) => new("query", null, userName, null)
    {
        RelationCode = "USER_EMAIL",
        DirectionCode = "LEFT_TO_RIGHT",
        SourceEntityType = RagChatEntityType.USER
    };

    private async Task<IReadOnlyDictionary<string, string>?> FindEmailByUserNameAsync(
        Guid userId,
        Guid appId,
        RagChatIntent intent,
        IReadOnlyList<RagExplorerRow> rows,
        CancellationToken ct)
    {
        var leftHasUser = EntityTypeFor(intent, useLeft: true) == RagChatEntityType.USER;
        var rightHasUser = EntityTypeFor(intent, useLeft: false) == RagChatEntityType.USER;
        if (!leftHasUser && !rightHasUser) return null;

        var userNames = rows.SelectMany(row => new[]
            {
                leftHasUser ? row.LeftCode : null,
                rightHasUser ? row.RightCode : null
            })
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var emailByUserName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var userName in userNames)
        {
            var emailLookup = new RagChatIntent("query", null, userName, null)
            {
                RelationCode = "USER_EMAIL",
                DirectionCode = "LEFT_TO_RIGHT",
                SourceEntityType = RagChatEntityType.USER
            };
            var emailRows = await _repository.ExploreAsync(userId, appId, emailLookup, ct);
            var email = emailRows
                .Where(row => string.Equals(row.LeftCode, userName, StringComparison.OrdinalIgnoreCase) &&
                    IsValidSelectableEmail(row.Detail ?? string.Empty))
                .Select(row => row.Detail!.Trim())
                .FirstOrDefault();
            if (email is not null) emailByUserName[userName!] = email;
        }
        return emailByUserName;
    }

    private static RagChatIntent BuildRoleHomonymLookup(RagChatIntent roleIntent) => new("query", null, roleIntent.SubjectQuery, null)
    {
        RelationCode = "APPLICATION_USER",
        DirectionCode = "LEFT_TO_RIGHT",
        ApplicationQuery = roleIntent.ApplicationQuery,
        SourceEntityType = RagChatEntityType.USER,
        OutputEntityType = RagChatEntityType.APPLICATION
    };

    private static IReadOnlyList<RagExplorerRow> FilterRoleHomonymLookupToApplication(
        IReadOnlyList<RagExplorerRow> rows,
        string? applicationQuery)
    {
        if (string.IsNullOrWhiteSpace(applicationQuery)) return Array.Empty<RagExplorerRow>();

        var expected = NormalizeText(CanonicalizeApplicationQuery(applicationQuery) ?? applicationQuery);
        return rows.Where(row =>
                MatchesApplication(row.LeftCode) || MatchesApplication(row.LeftName) || MatchesApplication(row.AppName))
            .ToArray();

        bool MatchesApplication(string? candidate) =>
            !string.IsNullOrWhiteSpace(candidate) &&
            string.Equals(NormalizeText(candidate), expected, StringComparison.Ordinal);
    }

    private static IReadOnlyList<RagExplorerRow> PreferExactUserName(RagChatIntent intent, IReadOnlyList<RagExplorerRow> rows)
    {
        if (intent.RelationCode != "APPLICATION_USER" ||
            string.IsNullOrWhiteSpace(intent.SubjectQuery)) return rows;

        var userOnRight = IsUserOnRight(intent);
        var exact = rows.Where(row =>
            string.Equals(userOnRight ? row.RightCode : row.LeftCode, intent.SubjectQuery, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(userOnRight ? row.RightName : row.LeftName, intent.SubjectQuery, StringComparison.OrdinalIgnoreCase)).ToArray();
        return exact.Length > 0 ? exact : rows;
    }

    private static string FormatAnswer(RagChatIntent intent, IReadOnlyList<RagExplorerRow> rows) => PresentationText(ProjectAnswer(intent, rows));
    private static string PluralizeEntity(string entity)=>entity switch { "Compañía" => "Compañías", "Aplicación" => "Aplicaciones", "Pantalla" => "Pantallas", "Rol" => "Roles", "Usuario" => "Usuarios", "Dispositivo" => "Dispositivos", "Pantalla visible" => "Pantallas visibles", _ => entity };
    private static string Code(string? code)=>string.IsNullOrWhiteSpace(code)?"":$" ({code})";
    private static string EntityName(string relation,string direction,bool right){var forward=relation switch{"COMPANY_APPLICATION"=>new[]{"Compañía","Aplicación"},"APPLICATION_SCREEN"=>new[]{"Aplicación","Pantalla"},"SCREEN_ROLE"=>new[]{"Pantalla","Rol"},"ROLE_USER"=>new[]{"Rol","Usuario"},"APPLICATION_USER"=>new[]{"Aplicación","Usuario"},"USER_DEVICE"=>new[]{"Usuario","Dispositivo"},"USER_VISIBLE_SCREENS"=>new[]{"Usuario","Pantalla visible"},"APPLICATION_ROLE"=>new[]{"Aplicación","Rol"},"COMPANY_SCREEN"=>new[]{"Compañía","Pantalla"},"COMPANY_ROLE"=>new[]{"Compañía","Rol"},"COMPANY_APPLICATION_USER"=>new[]{"Compañía","Usuario"},_=>new[]{"Entidad","Entidad"}};if(direction=="RIGHT_TO_LEFT")Array.Reverse(forward);return forward[right?1:0];}
}









