using System.Text.Json;

namespace Mantarraya.Auth.Api.Models.RagMarVirtual;

public sealed record ApplicationRegistrationViewRequest(Guid ConversationId, Guid ClientViewNonce)
{
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

public sealed record ApplicationRegistrationCaptureRequest(
    Guid ConversationId, Guid ViewId, Guid ClientRequestId, string Field, string Value,
    Guid? OperationId = null, int? Revision = null)
{
    public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape() => ConversationId != Guid.Empty && ViewId != Guid.Empty && ClientRequestId != Guid.Empty &&
        Value is not null && (Field is "name" or "code") && (Extra is null || Extra.Count == 0) &&
        ((OperationId is null && Revision is null && Field == "name") || (OperationId is { } id && id != Guid.Empty && Revision is > 0));
}

public sealed record ApplicationRegistrationActionRequest(Guid ConversationId, Guid ViewId, Guid OperationId, int? Revision = null)
{
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

public sealed record ApplicationRegistrationError(string Field, string Code, string Message);

public sealed record ApplicationRegistrationSnapshot(
    int Version, Guid? ConversationId, Guid? ViewId, Guid? OperationId, int? Revision, string? State,
    string? Name, string? Code, Guid? ResultApplicationId, IReadOnlyList<ApplicationRegistrationError> Errors,
    bool CanConfirm, bool IsCurrent, bool Replayed, string Message);

public sealed record ApplicationRegistrationApiError(string Code, string Message, string? Field = null,
    ApplicationRegistrationSnapshot? Snapshot = null);

public sealed record GuidedConversationOpenRequest(string FlowKind, Guid CreationRequestId)
{
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

public sealed record GuidedConversationMessage(long Id, string Text);

public sealed record GuidedConversationPanelState(Guid? ViewId, Guid? OperationId, int? Revision,
    string? State, string? Name, string? Code, bool CanConfirm, bool IsCurrent);

public sealed record GuidedConversationOpenResult(Guid ConversationId, Guid GuidedFlowId, string FlowKind,
    string State, string ActiveStep, int? Revision, GuidedConversationMessage Command,
    GuidedConversationMessage FirstQuestion, GuidedConversationPanelState Panel, bool Replayed);

public sealed record GuidedConversationCancelRequest(Guid ConversationId, Guid CancelRequestId)
{
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

public sealed record GuidedConversationCancelResult(string State, bool Replayed);
