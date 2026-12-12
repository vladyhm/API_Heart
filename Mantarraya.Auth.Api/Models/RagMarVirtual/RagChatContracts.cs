using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.RagMarVirtual;

public sealed record RagChatRequest(string? Question, Guid? ConversationId)
{
    public CompanyRegistrationChatMetadata? CompanyRegistration { get; init; }
    [JsonExtensionData] public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; init; }
}
public sealed record RagChatListRequest();
public sealed record RagChatOpenRequest(Guid ConversationId);
public sealed record RagChatResponse(Guid ConversationId, string Intent, string Answer, IReadOnlyList<RagChatUserAccess> Users, IReadOnlyList<RagChatCandidate> Candidates, bool ClarificationRequired, RagChatPresentation? Presentation = null);
public sealed record RagChatUserAccess(string Name, string UserName, bool IsActive, bool IsBlocked, bool IsDeleted, bool EmailActivated, bool? SalesActivationStatus, bool IsApplicationMember, bool IsMembershipActive, IReadOnlyList<string> Roles, IReadOnlyList<RagChatScreenAccess> Screens);
public sealed record RagChatScreenAccess(string Code, string? Title, string Route, bool IsActive, bool IsGranted, bool IsEffective);
public sealed record RagChatCandidate(string Name, string UserName);
public sealed record RagChatScreenCandidate(string ScreenCode, string? ScreenTitle, string ScreenRoute);
public sealed record RagChatConversation(Guid ConversationId, string Title, DateTime UpdatedAt);
public sealed record RagChatMessage(string Role, string Content, string? Intent, DateTime CreatedAt, RagChatPresentation? Presentation = null);
public sealed record RagChatPresentation(
    string Kind,
    string Heading,
    IReadOnlyList<RagPresentationGroup>? Groups = null,
    IReadOnlyList<string>? Items = null,
    string? Suggestion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? SelectionVersion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RagChatSelectableContent? SelectableContent = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CompanyRegistrationSnapshot? CompanyRegistration { get; init; }
}

public sealed record RagPresentationGroup(string Heading, IReadOnlyList<string> Items, string? CommonAttributes = null);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RagChatEntityType { COMPANY, APPLICATION, SCREEN, ROLE, USER, DEVICE }

public sealed record RagChatEntityReference(
    RagChatEntityType EntityType,
    Guid EntityId,
    string DisplayLabel,
    string InsertionText);

public sealed record RagChatTextFragment(
    string Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RagChatEntityReference? Entity = null);

public sealed record RagChatSelectableGroup(
    IReadOnlyList<RagChatTextFragment> Heading,
    IReadOnlyList<IReadOnlyList<RagChatTextFragment>> Items,
    IReadOnlyList<RagChatTextFragment>? CommonAttributes = null);

public sealed record RagChatSelectableContent(
    IReadOnlyList<RagChatTextFragment> Heading,
    IReadOnlyList<IReadOnlyList<RagChatTextFragment>>? Items = null,
    IReadOnlyList<RagChatSelectableGroup>? Groups = null,
    string? Suggestion = null);
public sealed record RagChatConversationDetail(RagChatConversation Conversation, IReadOnlyList<RagChatMessage> Messages);

public sealed record RagChatIntent(string Intent, string? ApplicationCode, string? SubjectQuery, string? ScreenQuery)
{
    public RagChatEntityType? CatalogEntityType { get; init; }
    public RagChatEntityType? OutputEntityType { get; init; }
    public RagChatEntityType? SourceEntityType { get; init; }
    public string RelationCode { get; init; } = "";
    public string DirectionCode { get; init; } = "LEFT_TO_RIGHT";
    public string? CompanyQuery { get; init; }
    public string? ApplicationQuery { get; init; }
    public bool IncludeCodes { get; init; }
    public bool IncludeRoutes { get; init; }
    public bool NeedsClarification { get; init; }
    public bool ListEntityOnly { get; init; }
    public string? ClarificationText { get; init; }
    public string? LocalMessage { get; init; }
    public string? NoMatchText { get; init; }
}

public sealed record RagExplorerRow
{
    // Dapper's Chat_ExploreAccess result set has eight columns, while the
    // additional identity/scope values are presentation-only and are not returned
    // by the stored procedure. Keep a parameterless constructor for column mapping.
    public RagExplorerRow() { }

    public RagExplorerRow(
        string? leftName,
        string? leftCode,
        string? rightName,
        string? rightCode,
        string? leftStatus,
        string? rightStatus,
        string? detail,
        DateTime? lastSeen,
        string? leftIdentity = null,
        string? rightIdentity = null,
        string? appName = null)
    {
        LeftName = leftName;
        LeftCode = leftCode;
        RightName = rightName;
        RightCode = rightCode;
        LeftStatus = leftStatus;
        RightStatus = rightStatus;
        Detail = detail;
        LastSeen = lastSeen;
        LeftIdentity = leftIdentity;
        RightIdentity = rightIdentity;
        AppName = appName;
    }

    public string? LeftName { get; set; }
    public string? LeftCode { get; set; }
    public string? RightName { get; set; }
    public string? RightCode { get; set; }
    public string? LeftStatus { get; set; }
    public string? RightStatus { get; set; }
    public string? Detail { get; set; }
    public DateTime? LastSeen { get; set; }
    public string? LeftIdentity { get; set; }
    public string? RightIdentity { get; set; }
    public string? AppName { get; set; }
}
public sealed record RagChatContext(string? RelationCode, string? DirectionCode, string? SubjectQuery, string? CompanyQuery, string? ApplicationQuery, bool ListEntityOnly, DateTime ExpiresAtUtc);
public sealed record RagChatQueryResult(string Outcome, string ApplicationCode, string? AccessReason, IReadOnlyList<RagChatCandidate> Candidates, IReadOnlyList<RagChatScreenCandidate> ScreenCandidates, IReadOnlyList<RagChatAccessRow> Rows);
public sealed class RagChatQueryMeta
{
    public string Outcome { get; set; } = ""; public string ApplicationCode { get; set; } = ""; public int MatchCount { get; set; } public string? AccessReason { get; set; } public string? ScreenCode { get; set; } public string? ScreenTitle { get; set; } public string? ScreenRoute { get; set; } public bool? ScreenIsActive { get; set; }
}
public sealed class RagChatAccessRow
{
    public Guid UserId { get; set; } public string? Name { get; set; } public string? UserName { get; set; } public bool IsActive { get; set; } public bool IsBlocked { get; set; } public bool IsDeleted { get; set; } public bool EmailActivated { get; set; } public bool? SalesActivationStatus { get; set; } public bool IsApplicationMember { get; set; } public bool IsMembershipActive { get; set; } public string? RoleName { get; set; } public string? ScreenCode { get; set; } public string? ScreenTitle { get; set; } public string? ScreenRoute { get; set; } public bool? ScreenIsActive { get; set; } public bool? HasRoleGrant { get; set; } public bool? HasEffectiveAccess { get; set; } public string? AccessReason { get; set; }
}
public sealed record RagChatAgentResponse(string Accion, string? ConsultaReformulada, string MensajeAlUsuario);

public sealed record RagChatFoundryOptions
{
    public string AgentEndpoint { get; init; } = "https://marvi-mno3bsdf-eastus2.services.ai.azure.com/api/projects/marvi-mno3bsdf-eastus2-project/agents/faro-control-accesos/endpoint/protocols/openai/responses";
    public const string SectionName = "FaroChat:Foundry"; public string? ApiKey { get; init; } public string Endpoint { get; init; } = "https://marvi-mno3bsdf-eastus2.services.ai.azure.com/openai/v1/"; public string Model { get; init; } = "faro-chat"; public int TimeoutSeconds { get; init; } = 30; public int AgentTimeoutSeconds { get; init; } = 60;
}
public sealed class RagChatApiError
{
    public RagChatApiError(string code, string message) { Code = code; Message = message; } public string Code { get; } public string Message { get; }
}


