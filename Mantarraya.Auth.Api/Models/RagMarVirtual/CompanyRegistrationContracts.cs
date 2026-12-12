using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.RagMarVirtual;

public sealed record CompanyRegistrationChatMetadata
{
    public int Version { get; init; }
    public Guid ClientViewNonce { get; init; }
    public Guid ClientRequestId { get; init; }
    public Guid? ViewId { get; init; }
    public Guid? OperationId { get; init; }
    public int? Revision { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}

public sealed record CompanyRegistrationError(string Field, string Code, string Message);

public sealed record CompanyRegistrationSnapshot(
    int Version,
    Guid? ConversationId,
    Guid? ViewId,
    Guid? OperationId,
    int? Revision,
    string? State,
    string? Code,
    string? Name,
    DateTime? ExpiresAtUtc,
    IReadOnlyList<CompanyRegistrationError> Errors,
    bool CanConfirm,
    bool CanReject,
    bool Replayed,
    bool IsCurrent,
    string Message);

public sealed record CompanyRegistrationViewRequest(Guid ConversationId, Guid ClientViewNonce)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}

public sealed record CompanyRegistrationCaptureRequest(
    Guid ConversationId,
    Guid ClientViewNonce,
    Guid ClientRequestId,
    Guid ViewId,
    Guid? OperationId,
    int? Revision,
    string Field,
    string Value)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }

    public bool HasValidShape() => ConversationId != Guid.Empty && ClientViewNonce != Guid.Empty &&
        ClientRequestId != Guid.Empty && ViewId != Guid.Empty && Value is not null &&
        (Extra is null || Extra.Count == 0) &&
        (string.Equals(Field, "name", StringComparison.Ordinal) || string.Equals(Field, "code", StringComparison.Ordinal)) &&
        (OperationId is null
            ? Revision is null && string.Equals(Field, "name", StringComparison.Ordinal)
            : OperationId != Guid.Empty && Revision is > 0);
}

public sealed record CompanyRegistrationActionRequest(Guid ConversationId, Guid ViewId, Guid OperationId, int? Revision = null)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}

public sealed record CompanyRegistrationApiError(string Code, string Message, CompanyRegistrationSnapshot? Snapshot = null);
