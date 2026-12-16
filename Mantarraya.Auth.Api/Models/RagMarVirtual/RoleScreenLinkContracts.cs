using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.RagMarVirtual;

public sealed record RoleScreenLinkRoleSearchRequest(string? Query, int? ScreenId, int? RoleId)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape() => (string.IsNullOrWhiteSpace(Query) ? RoleId is > 0 : Query.Trim().Length <= 200)
        && (RoleId is null or > 0) && (ScreenId is null or > 0) && (Extra is null || Extra.Count == 0);
}

public sealed record RoleScreenLinkScreenSearchRequest(string? Query, int? RoleId, int? ScreenId)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape() => (string.IsNullOrWhiteSpace(Query) ? ScreenId is > 0 : Query.Trim().Length <= 200)
        && (RoleId is null or > 0) && (ScreenId is null or > 0) && (Extra is null || Extra.Count == 0);
}

public sealed record RoleScreenLinkRequest(int RoleId, int ScreenId)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape() => RoleId > 0 && ScreenId > 0 && (Extra is null || Extra.Count == 0);
}

public sealed record RoleScreenLinkRoleOption(int RoleId, string Name, string? Description,
    Guid ApplicationId, string ApplicationName, string ApplicationCode);
public sealed record RoleScreenLinkScreenOption(int ScreenId, string Code, string? Title, string Route,
    Guid ApplicationId, string ApplicationName, string ApplicationCode);
public sealed record RoleScreenLinkSearchResponse<T>(IReadOnlyList<T> Items);
public sealed record RoleScreenLinkSnapshot(string State, int RoleId, int ScreenId, Guid ApplicationId);
public sealed record RoleScreenLinkError(string Code, string Message);
