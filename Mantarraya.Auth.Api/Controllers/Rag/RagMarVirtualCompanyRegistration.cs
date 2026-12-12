using System.Text.Json;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Controllers.Rag;

public sealed partial class RagMarVirtualController
{
    private const string CompanyRegistrationCommand = "Dar de alta una compañía";
    private const string CompanyRegistrationPrompt = "¿Cuál es el código y el nombre de la compañía?";

    [HttpPost("company-registration/v1/view")]
    public async Task<IActionResult> CompanyRegistrationView([FromBody] CompanyRegistrationViewRequest? request, CancellationToken ct)
    {
        if (Request.QueryString.HasValue) return BadRequest(new RagChatApiError("QUERY_NOT_ALLOWED", "La solicitud no admite parámetros en la URL."));
        if (request is null || request.ConversationId == Guid.Empty || request.ClientViewNonce == Guid.Empty || HasExtra(request.Extra))
            return BadRequest(new RagChatApiError("INVALID_REQUEST", "La apertura contiene datos inválidos o campos no admitidos."));
        if (!TryGetOperator(out var userId, out var appId)) return Unauthorized(new RagChatApiError("INVALID_SESSION", "La sesión de Faro no es válida."));
        try
        {
            var row = await _repository.CompanyRegistrationAsync("OPEN_VIEW", userId, appId, request.ConversationId,
                request.ClientViewNonce, null, null, null, null, false, null, false, null, null, null, null, ct);
            return Ok(ToPublicSnapshot(row));
        }
        catch (SqlException ex) { return MapCompanyRegistrationSqlError(ex); }
    }

    [HttpPost("company-registration/v1/capture")]
    public async Task<IActionResult> CompanyRegistrationCapture([FromBody] CompanyRegistrationCaptureRequest? request, CancellationToken ct)
    {
        if (Request.QueryString.HasValue) return BadRequest(new RagChatApiError("QUERY_NOT_ALLOWED", "La solicitud no admite parámetros en la URL."));
        if (request is null || !request.HasValidShape())
            return BadRequest(new RagChatApiError("INVALID_REQUEST", "La captura contiene datos inválidos o campos no admitidos."));
        if (!TryGetOperator(out var userId, out var appId))
            return Unauthorized(new RagChatApiError("INVALID_SESSION", "La sesión de Faro no es válida."));

        var isBeginning = request.OperationId is null;
        var hasCode = string.Equals(request.Field, "code", StringComparison.Ordinal);
        var hasName = string.Equals(request.Field, "name", StringComparison.Ordinal);
        try
        {
            if (!isBeginning && hasCode)
            {
                var current = await _repository.CompanyRegistrationAsync("STATUS", userId, appId, request.ConversationId,
                    null, null, request.ViewId, request.OperationId, null, false, null, false, null, null, null, null, ct);
                if (current.State == "EXPIRED") return Conflict(new CompanyRegistrationApiError("FLOW_EXPIRED", "La propuesta venció. Inicia una nueva alta.", ToPublicSnapshot(current)));
                if (current.IsCurrent != true || current.State is "CANCELLED" or "COMMITTED")
                    return Conflict(new CompanyRegistrationApiError("VIEW_EXPIRED", "La propuesta dejó de estar vigente.", ToPublicSnapshot(current)));
                if (current.Name is null || current.NameErrorCode is not null)
                    return UnprocessableEntity(new CompanyRegistrationApiError("FIELD_ORDER", "Corrige primero el nombre de la compañía.", ToPublicSnapshot(current)));
            }

            var row = await _repository.CompanyRegistrationAsync(
                isBeginning ? "BEGIN_CAPTURE" : "UPDATE", userId, appId, request.ConversationId,
                request.ClientViewNonce, request.ClientRequestId, request.ViewId, request.OperationId, request.Revision,
                hasCode, hasCode ? request.Value : null, hasName, hasName ? request.Value : null,
                null, null, null, ct);
            var snapshot = ToPublicSnapshot(row);
            if (row.State == "EXPIRED") return Conflict(new CompanyRegistrationApiError("FLOW_EXPIRED", "La propuesta venció. Inicia una nueva alta.", snapshot));
            var fieldErrorCode = CompanyRegistrationCaptureError.ForField(request.Field, row.CodeErrorCode, row.NameErrorCode);
            if (fieldErrorCode is "CODE_EXISTS" or "NAME_EXISTS")
            {
                return Conflict(new CompanyRegistrationApiError(fieldErrorCode, snapshot.Message, snapshot));
            }
            if (fieldErrorCode is "FIELD_REQUIRED" or "FIELD_TOO_LONG")
            {
                return UnprocessableEntity(new CompanyRegistrationApiError(fieldErrorCode, snapshot.Message, snapshot));
            }
            return Ok(snapshot);
        }
        catch (SqlException ex) { return MapCompanyRegistrationSqlError(ex); }
    }

    [HttpPost("company-registration/v1/status")]
    public Task<IActionResult> CompanyRegistrationStatus([FromBody] CompanyRegistrationActionRequest? request, CancellationToken ct) =>
        CompanyRegistrationAction("STATUS", request, ct);

    [HttpPost("company-registration/v1/confirm")]
    public Task<IActionResult> CompanyRegistrationConfirm([FromBody] CompanyRegistrationActionRequest? request, CancellationToken ct) =>
        CompanyRegistrationAction("CONFIRM", request, ct);

    [HttpPost("company-registration/v1/reject")]
    public Task<IActionResult> CompanyRegistrationReject([FromBody] CompanyRegistrationActionRequest? request, CancellationToken ct) =>
        CompanyRegistrationAction("REJECT", request, ct);

    private async Task<IActionResult> CompanyRegistrationAction(string action, CompanyRegistrationActionRequest? request, CancellationToken ct)
    {
        if (Request.QueryString.HasValue) return BadRequest(new RagChatApiError("QUERY_NOT_ALLOWED", "La solicitud no admite parámetros en la URL."));
        var needsRevision = action is "CONFIRM" or "REJECT";
        if (request is null || request.ConversationId == Guid.Empty || request.ViewId == Guid.Empty || request.OperationId == Guid.Empty ||
            (needsRevision && request.Revision is null or <= 0) || (!needsRevision && request.Revision is not null) || HasExtra(request.Extra))
            return BadRequest(new RagChatApiError("INVALID_REQUEST", "La acción contiene datos inválidos o campos no admitidos."));
        if (!TryGetOperator(out var userId, out var appId)) return Unauthorized(new RagChatApiError("INVALID_SESSION", "La sesión de Faro no es válida."));
        try
        {
            var row = await _repository.CompanyRegistrationAsync(action, userId, appId, request.ConversationId,
                null, null, request.ViewId, request.OperationId, request.Revision, false, null, false, null, null, null, null, ct);
            if ((action is "CONFIRM" or "STATUS") && row.State == "COMMITTED")
            {
                try
                {
                    await _repository.CompanyRegistrationAsync("RECONCILE_HISTORY", userId, appId, request.ConversationId,
                        null, null, request.ViewId, request.OperationId, request.Revision, false, null, false, null,
                        "Dar de alta una compañía", CompanyRegistrationMessage(row), JsonSerializer.Serialize(Presentation(row)), ct);
                }
                catch (SqlException historyEx)
                {
                    _logger.LogError("Company registration committed-history reconciliation failed. SQL error {SqlErrorNumber}.", historyEx.Number);
                }
            }
            if (row.State == "EXPIRED" && (action is "CONFIRM" or "REJECT"))
                return Conflict(new CompanyRegistrationApiError("FLOW_EXPIRED", "La propuesta venció. Inicia una nueva alta.", ToPublicSnapshot(row)));
            if (row.State == "COMMITTED" && action == "REJECT")
                return Conflict(new CompanyRegistrationApiError("ALREADY_COMMITTED", "El alta ya se confirmó.", ToPublicSnapshot(row)));
            if (action == "CONFIRM" && (row.CodeErrorCode == "CODE_EXISTS" || row.NameErrorCode == "NAME_EXISTS"))
            {
                var code = row.CodeErrorCode == "CODE_EXISTS" ? "CODE_EXISTS" : "NAME_EXISTS";
                return Conflict(new CompanyRegistrationApiError(code, code == "CODE_EXISTS" ? "El código ya existe." : "El nombre ya existe.", ToPublicSnapshot(row)));
            }
            if (action == "CONFIRM" && ((row.CodeErrorCode is "FIELD_REQUIRED" or "FIELD_TOO_LONG") || (row.NameErrorCode is "FIELD_REQUIRED" or "FIELD_TOO_LONG")))
            {
                var validationCode = row.CodeErrorCode is "FIELD_REQUIRED" or "FIELD_TOO_LONG" ? row.CodeErrorCode : row.NameErrorCode!;
                return UnprocessableEntity(new CompanyRegistrationApiError(validationCode, "Corrige los datos obligatorios antes de confirmar.", ToPublicSnapshot(row)));
            }
            return Ok(ToPublicSnapshot(row));
        }
        catch (SqlException ex) when (action == "CONFIRM" && (ex.Number is 51703 or 1205 or 1222))
        {
            return StatusCode(503, new RagChatApiError("OPERATION_UNKNOWN", "No se conoce el resultado del guardado. Consulta el estado antes de reintentar."));
        }
        catch (SqlException ex) { return MapCompanyRegistrationSqlError(ex, action); }
    }

    private IActionResult MapCompanyRegistrationSqlError(SqlException ex, string? action = null) => ex.Number switch
    {
        51701 => BadRequest(new RagChatApiError("INVALID_REQUEST", "La solicitud contiene datos inválidos.")),
        51601 => StatusCode(403, new RagChatApiError("CHAT_ACCESS_DENIED", "La sesión ya no tiene acceso vigente al chat.")),
        51704 when action == "STATUS" => NotFound(new RagChatApiError("FLOW_NOT_FOUND", "No se encontró el flujo solicitado.")),
        51704 => NotFound(new RagChatApiError("OPERATION_NOT_FOUND", "No se encontró la propuesta solicitada.")),
        51705 or 51708 => Conflict(new RagChatApiError("ALREADY_COMMITTED", "El alta ya se confirmó.")),
        51706 => Conflict(new RagChatApiError("FLOW_EXPIRED", "La propuesta venció. Inicia una nueva alta.")),
        51707 => Conflict(new RagChatApiError("SUMMARY_STALE", "Los datos cambiaron. Revisa y confirma el resumen vigente.")),
        51702 => Conflict(new RagChatApiError("SUMMARY_STALE", "Completa los datos antes de confirmar el alta.")),
        51703 or 1205 or 1222 => StatusCode(503, new RagChatApiError("RETRYABLE_CONFLICT", "No se pudo completar la operación. Reintenta la misma acción.")),
        _ => PersistenceUnavailable(ex)
    };

    private IActionResult PersistenceUnavailable(SqlException ex)
    {
        _logger.LogError("Company registration persistence failed. SQL error {SqlErrorNumber}.", ex.Number);
        return StatusCode(503, new RagChatApiError("PERSISTENCE_UNAVAILABLE", "No se obtuvo respuesta del guardado. Consulta el estado o reintenta la misma acción."));
    }

    private static bool HasExtra(Dictionary<string, JsonElement>? extra) => extra is { Count: > 0 };

    private static CompanyRegistrationSnapshot ToPublicSnapshot(RagMarVirtualRepository.CompanyRegistrationSnapshotRow row)
    {
        var state = row.State;
        var errors = new List<CompanyRegistrationError>();
        AddError(errors, "code", row.CodeErrorCode);
        AddError(errors, "name", row.NameErrorCode);
        var current = row.IsCurrent == true;
        var code = state == "COMMITTED" ? row.ResultCode : row.Code;
        var name = state == "COMMITTED" ? row.ResultName : row.Name;
        return new CompanyRegistrationSnapshot(1, row.ConversationId, row.ViewId, row.OperationId, row.Revision,
            state, code, name, row.ExpiresAtUtc is DateTime expires ? DateTime.SpecifyKind(expires, DateTimeKind.Utc) : null, errors,
            current && state == "READY" && errors.Count == 0,
            current && state is "CAPTURING" or "READY",
            row.Replayed, current, CompanyRegistrationMessage(row));
    }

    private static void AddError(List<CompanyRegistrationError> errors, string field, string? code)
    {
        if (code is null) return;
        var label = field == "code" ? "El código" : "El nombre";
        var message = code switch
        {
            "FIELD_REQUIRED" => $"{label} es obligatorio.",
            "FIELD_TOO_LONG" => field == "code" ? "El código admite hasta 50 unidades UTF-16." : "El nombre admite hasta 100 unidades UTF-16.",
            "CODE_EXISTS" => "El código ya existe. Escribe un código distinto.",
            "NAME_EXISTS" => "El nombre ya existe. Escribe un nombre distinto.",
            _ => "Corrige este dato."
        };
        errors.Add(new CompanyRegistrationError(field, code, message));
    }

    private static string CompanyRegistrationMessage(RagMarVirtualRepository.CompanyRegistrationSnapshotRow row)
    {
        if (row.OperationId is null) return string.Empty;
        var code = row.State == "COMMITTED" ? row.ResultCode : row.Code;
        var name = row.State == "COMMITTED" ? row.ResultName : row.Name;
        if (row.State == "COMMITTED") return $"Compañía {name} ({code}) registrada. No se asignaron aplicaciones ni accesos.";
        if (row.State == "CANCELLED") return "Se canceló el alta. No se guardó ninguna compañía.";
        if (row.State == "EXPIRED" || row.IsCurrent == false) return "La propuesta venció o dejó de estar vigente. Inicia una nueva alta.";
        if (row.State == "READY") return $"Vas a registrar {name} con el código {code}. ¿Confirmas el alta?";
        if (row.CodeErrorCode is not null || row.NameErrorCode is not null)
            return string.Join(" ", new[] { row.CodeErrorCode, row.NameErrorCode }
                .Where(x => x is not null).Select(x => x switch
                {
                    "CODE_EXISTS" => "El código ya existe; corrígelo.",
                    "NAME_EXISTS" => "El nombre ya existe; corrígelo.",
                    "FIELD_TOO_LONG" => "El dato excede el límite; corrígelo.",
                    _ => "Falta un dato obligatorio; complétalo."
                }).Distinct());
        return CompanyRegistrationPrompt;
    }

    private static RagChatPresentation Presentation(RagMarVirtualRepository.CompanyRegistrationSnapshotRow row) =>
        new("company_registration", CompanyRegistrationMessage(row)) { CompanyRegistration = ToPublicSnapshot(row) };

    private async Task<IActionResult> ProcessCompanyRegistrationChat(RagChatRequest request, string question, Guid userId, Guid appId, CancellationToken ct)
    {
        var metadata = request.CompanyRegistration;
        if (metadata is null || metadata.Version != 1 || metadata.ClientViewNonce == Guid.Empty || metadata.ClientRequestId == Guid.Empty ||
            HasExtra(metadata.Extra) || HasExtra(request.Extra))
            return BadRequest(new RagChatApiError(metadata?.Version is not null and not 1 ? "UNSUPPORTED_VERSION" : "INVALID_REQUEST",
                "La solicitud de alta contiene metadatos inválidos."));

        try
        {
            RagMarVirtualRepository.CompanyRegistrationSnapshotRow row;
            if (string.Equals(question, CompanyRegistrationCommand, StringComparison.Ordinal))
            {
                if (metadata.OperationId is not null || metadata.Revision is not null)
                    return BadRequest(new RagChatApiError("INVALID_REQUEST", "El inicio no admite una propuesta previa."));
                var opening = Presentation(new RagMarVirtualRepository.CompanyRegistrationSnapshotRow
                {
                    State = "CAPTURING", IsCurrent = true
                });
                row = await _repository.CompanyRegistrationAsync("BEGIN", userId, appId, request.ConversationId,
                    metadata.ClientViewNonce, metadata.ClientRequestId, metadata.ViewId, null, null,
                    false, null, false, null, question, CompanyRegistrationPrompt, JsonSerializer.Serialize(opening), ct);
            }
            else
            {
                if (metadata.ViewId is null || metadata.OperationId is null || metadata.Revision is null || metadata.Revision <= 0)
                    return BadRequest(new RagChatApiError("INVALID_REQUEST", "La captura requiere una propuesta vigente."));
                var parsed = ParseCompanyFields(question);
                if (parsed.Ambiguous)
                {
                    row = await _repository.CompanyRegistrationAsync("STATUS", userId, appId, request.ConversationId,
                        null, null, metadata.ViewId, metadata.OperationId, null, false, null, false, null, null, null, null, ct);
                    var clarification = "El formato es ambiguo. Escribe un solo código y un solo nombre; conservé los datos válidos sin cambios.";
                    var unchanged = ToPublicSnapshot(row) with { Message = clarification };
                    try
                    {
                        await _repository.SaveConversationTurnAsync(userId, appId, request.ConversationId, question,
                            clarification, "clarify", ct,
                            new RagChatPresentation("company_registration", clarification) { CompanyRegistration = unchanged });
                    }
                    catch (SqlException historyEx)
                    {
                        _logger.LogError("Company registration clarification history save failed. SQL error {SqlErrorNumber}.", historyEx.Number);
                    }
                    return Ok(new RagChatResponse(row.ConversationId ?? request.ConversationId ?? Guid.Empty,
                        "clarify", clarification, [], [], true,
                        new RagChatPresentation("company_registration", clarification) { CompanyRegistration = unchanged }));
                }
                row = await _repository.CompanyRegistrationAsync("UPDATE", userId, appId, request.ConversationId,
                    metadata.ClientViewNonce, metadata.ClientRequestId, metadata.ViewId, metadata.OperationId, metadata.Revision,
                    parsed.HasCode, parsed.Code, parsed.HasName, parsed.Name, null, null, null, ct);
                var current = ToPublicSnapshot(row);
                try
                {
                    await _repository.SaveConversationTurnAsync(userId, appId, request.ConversationId, question,
                        current.Message, "company_registration", ct, Presentation(row));
                }
                catch (SqlException historyEx)
                {
                    _logger.LogError("Company registration draft-history save failed. SQL error {SqlErrorNumber}.", historyEx.Number);
                }
                if (row.CodeErrorCode is "CODE_EXISTS" or "NAME_EXISTS" || row.NameErrorCode is "CODE_EXISTS" or "NAME_EXISTS")
                {
                    var code = row.CodeErrorCode is "CODE_EXISTS" or "NAME_EXISTS" ? row.CodeErrorCode : row.NameErrorCode!;
                    return Conflict(new CompanyRegistrationApiError(code, current.Message, current));
                }
                if (row.CodeErrorCode is "FIELD_REQUIRED" or "FIELD_TOO_LONG" || row.NameErrorCode is "FIELD_REQUIRED" or "FIELD_TOO_LONG")
                {
                    var code = row.CodeErrorCode is "FIELD_REQUIRED" or "FIELD_TOO_LONG" ? row.CodeErrorCode : row.NameErrorCode!;
                    return UnprocessableEntity(new CompanyRegistrationApiError(code, current.Message, current));
                }
            }
            var snapshot = ToPublicSnapshot(row);
            var answer = snapshot.Message;
            var resultIntent = row.State == "READY" ? "company_registration" : "clarify";
            return Ok(new RagChatResponse(row.ConversationId ?? request.ConversationId ?? Guid.Empty,
                resultIntent, answer, [], [], row.State != "READY", Presentation(row)));
        }
        catch (SqlException ex) { return MapCompanyRegistrationSqlError(ex); }
    }

    private sealed record ParsedCompanyFields(bool HasCode, string? Code, bool HasName, string? Name, bool Ambiguous);

    private static ParsedCompanyFields ParseCompanyFields(string question)
    {
        var segments = new List<string>();
        var buffer = new System.Text.StringBuilder();
        var quoted = false;
        var escaped = false;
        foreach (var ch in question)
        {
            if (escaped) { buffer.Append(ch); escaped = false; continue; }
            if (quoted && ch == '\\') { buffer.Append(ch); escaped = true; continue; }
            if (ch == '"') { quoted = !quoted; buffer.Append(ch); continue; }
            if (ch == '|' && !quoted) { segments.Add(buffer.ToString()); buffer.Clear(); continue; }
            buffer.Append(ch);
        }
        segments.Add(buffer.ToString());
        string? code = null, name = null;
        var seenCode = false; var seenName = false; var invalidCode = false; var invalidName = false;
        var ambiguous = false;
        if (quoted || escaped) ambiguous = true;
        foreach (var segment in segments)
        {
            var separator = segment.IndexOf(':');
            if (separator < 0) continue;
            var label = segment[..separator].Trim();
            var raw = segment[(separator + 1)..].Trim(' ');
            var isCode = label.Equals("Código", StringComparison.OrdinalIgnoreCase) || label.Equals("Codigo", StringComparison.OrdinalIgnoreCase);
            var isName = label.Equals("Nombre", StringComparison.OrdinalIgnoreCase);
            if (!isCode && !isName) continue;
            var parsed = ParseCompanyValue(raw, out var valid);
            if (isCode)
            {
                if (seenCode || !valid) { invalidCode = true; ambiguous = true; }
                else code = parsed;
                seenCode = true;
            }
            else
            {
                if (seenName || !valid) { invalidName = true; ambiguous = true; }
                else name = parsed;
                seenName = true;
            }
        }
        return new ParsedCompanyFields(seenCode, invalidCode ? null : code, seenName, invalidName ? null : name, ambiguous);
    }

    private static string? ParseCompanyValue(string raw, out bool valid)
    {
        valid = true;
        if (raw.Length == 0) return null;
        if (!raw.StartsWith('"')) return raw.Trim(' ');
        try
        {
            if (!raw.EndsWith('"')) { valid = false; return null; }
            return JsonSerializer.Deserialize<string>(raw)?.Trim(' ');
        }
        catch (JsonException) { valid = false; return null; }
    }
}

