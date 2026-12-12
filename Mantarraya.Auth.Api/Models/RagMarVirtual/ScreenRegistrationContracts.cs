using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.RagMarVirtual;

public sealed record ScreenRegistrationOpenRequest(Guid CreationRequestId)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape() => CreationRequestId != Guid.Empty && (Extra is null || Extra.Count == 0);
}

public sealed record ScreenRegistrationViewRequest(Guid ConversationId, Guid ViewId, Guid OperationId)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape() => ConversationId != Guid.Empty && ViewId != Guid.Empty && OperationId != Guid.Empty && (Extra is null || Extra.Count == 0);
}

public sealed record ScreenRegistrationCaptureRequest(
    Guid ConversationId, Guid ViewId, Guid OperationId, int Revision, string Field, string? Value)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }

    public bool HasValidShape()
    {
        if (ConversationId == Guid.Empty || ViewId == Guid.Empty || OperationId == Guid.Empty || Revision <= 0 ||
            Extra is { Count: > 0 } || Field is null) return false;
        return Field switch
        {
            "APPLICATION" => Guid.TryParse(Value, out var applicationId) && applicationId != Guid.Empty,
            "CODE" => !string.IsNullOrWhiteSpace(Value) && Value.Trim().Length <= 80,
            "ROUTE" => !string.IsNullOrWhiteSpace(Value) && Value.Trim().Length <= 200,
            "TITLE" => Value is not null && Value.Length <= 120,
            "SKIP_TITLE" or "SKIP_SORT_ORDER" => Value is null,
            "SORT_ORDER" => int.TryParse(Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _),
            _ => false
        };
    }
}

public sealed record ScreenRegistrationActionRequest(Guid ConversationId, Guid ViewId, Guid OperationId, int Revision)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape() => ConversationId != Guid.Empty && ViewId != Guid.Empty && OperationId != Guid.Empty && Revision > 0 && (Extra is null || Extra.Count == 0);
}

public sealed record ScreenRegistrationStatusRequest(Guid OperationId)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape() => OperationId != Guid.Empty && (Extra is null || Extra.Count == 0);
}

public sealed record ScreenRegistrationCancelRequest(Guid ConversationId, Guid ViewId, Guid OperationId)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape() => ConversationId != Guid.Empty && ViewId != Guid.Empty && OperationId != Guid.Empty && (Extra is null || Extra.Count == 0);
}

public sealed record ScreenRegistrationSnapshot(
    int Version, Guid? ConversationId, Guid? ViewId, Guid? OperationId, int? Revision,
    string? Status, string? CurrentStep, Guid? TargetApplicationId, string? Code, string? Route,
    string? Title, int? SortOrder, int? ResultScreenId, bool CanConfirm, string Message);

public sealed record ScreenRegistrationApiError(
    string Code, string Message, string? Field = null, ScreenRegistrationSnapshot? Snapshot = null);

public sealed record ScreenApplicationSearchRequest(string Query)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape() => !string.IsNullOrWhiteSpace(Query) && Query.Trim().Length <= 100 &&
        (Extra is null || Extra.Count == 0);
}

public sealed record ScreenApplicationOption(Guid ApplicationId, string Name, string Code);
public sealed record ScreenApplicationSearchResponse(IReadOnlyList<ScreenApplicationOption> Items);
