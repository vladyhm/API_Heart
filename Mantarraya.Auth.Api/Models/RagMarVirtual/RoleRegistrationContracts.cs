using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.RagMarVirtual;

public sealed record RoleRegistrationOpenRequest(Guid CreationRequestId)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape() => CreationRequestId != Guid.Empty && (Extra is null || Extra.Count == 0);
}

public sealed record RoleRegistrationViewRequest(Guid ConversationId, Guid ViewId, Guid OperationId)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape() => ConversationId != Guid.Empty && ViewId != Guid.Empty && OperationId != Guid.Empty && (Extra is null || Extra.Count == 0);
}

public sealed record RoleRegistrationCaptureRequest(Guid ConversationId, Guid ViewId, Guid OperationId, int Revision, string Field, string? Value)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape()
    {
        if (ConversationId == Guid.Empty || ViewId == Guid.Empty || OperationId == Guid.Empty || Revision <= 0 || Extra is { Count: > 0 }) return false;
        return Field switch
        {
            "APPLICATION" => Guid.TryParse(Value, out var appId) && appId != Guid.Empty,
            "NAME" => Value is not null && Value.Trim().Length is > 0 and <= 50,
            "DESCRIPTION" => Value is null || Value.Length <= 200,
            _ => false
        };
    }
}

public sealed record RoleRegistrationActionRequest(Guid ConversationId, Guid ViewId, Guid OperationId, int Revision)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape() => ConversationId != Guid.Empty && ViewId != Guid.Empty && OperationId != Guid.Empty && Revision > 0 && (Extra is null || Extra.Count == 0);
}

public sealed record RoleRegistrationStatusRequest(Guid OperationId)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape() => OperationId != Guid.Empty && (Extra is null || Extra.Count == 0);
}

public sealed record RoleRegistrationCancelRequest(Guid ConversationId, Guid ViewId, Guid OperationId)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape() => ConversationId != Guid.Empty && ViewId != Guid.Empty && OperationId != Guid.Empty && (Extra is null || Extra.Count == 0);
}

public sealed record RoleRegistrationSnapshot(int Version, Guid? ConversationId, Guid? ViewId, Guid? OperationId,
    int? Revision, string? Status, string? CurrentStep, Guid? TargetApplicationId, string? Name, string? Description,
    int? ResultRoleId, DateTime? ExpiresAtUtc, bool CanConfirm, string Message);

public sealed record RoleRegistrationApiError(string Code, string Message, string? Field = null, RoleRegistrationSnapshot? Snapshot = null);
