using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.RagMarVirtual;

public sealed record CompanyApplicationEntitySearchRequest(string Query)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape() => !string.IsNullOrWhiteSpace(Query) && Query.Trim().Length <= 200 && (Extra is null || Extra.Count == 0);
}

public sealed record CompanyApplicationLinkRequest(Guid CompanyId, Guid ApplicationId)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool HasValidShape() => CompanyId != Guid.Empty && ApplicationId != Guid.Empty && (Extra is null || Extra.Count == 0);
}

public sealed record CompanyApplicationLinkSearchItem(Guid CompanyId, string Name, string Code);
public sealed record CompanyApplicationLinkApplicationItem(Guid ApplicationId, string Name, string Code);
public sealed record CompanyApplicationLinkSearchResponse<T>(IReadOnlyList<T> Items);
public sealed record CompanyApplicationLinkSnapshot(string State, Guid CompanyId, Guid ApplicationId);
public sealed record CompanyApplicationLinkError(string Code, string Message);
