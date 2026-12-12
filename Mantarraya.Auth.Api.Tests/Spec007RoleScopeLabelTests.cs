using System.Reflection;
using System.Text.Json;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Models.RagMarVirtual;

public static class Spec007RoleScopeLabelTests
{
    private const string RoleId = "11111111-2222-3333-4444-555555555555";
    private static readonly RagExplorerRow RawRow = new("SPEC006CHAT68QA Screen HINEBA", "SPEC006CHAT68QA_SCREEN",
        "SPEC006CHAT68QA_ADMIN", RoleId, "Activa", "Definido", "HINEBA", null);
    private static readonly RagChatIntent Intent = new("query", null, "SPEC006CHAT68QA Screen HINEBA", null)
    {
        RelationCode = "SCREEN_ROLE", DirectionCode = "LEFT_TO_RIGHT",
        SourceEntityType = RagChatEntityType.SCREEN, OutputEntityType = RagChatEntityType.ROLE
    };
    private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Static;
    private static RagChatPresentation Project(RagChatIntent intent) =>
        (RagChatPresentation)typeof(RagMarVirtualController).GetMethod("ProjectAnswer", Flags)!.Invoke(null, [intent, new[] { RawRow }])!;

    public static void RawScreenRoleScopeChangesOnlySelectionLabel()
    {
        var implicitScope = Project(Intent);
        var explicitScope = Project(Intent with { ApplicationQuery = "HINEBA" });
        var fragment = implicitScope.SelectableContent!.Groups!.Single().Items.Single().Single();
        var role = fragment.Entity;
        if (role is not { EntityType: RagChatEntityType.ROLE, DisplayLabel: "SPEC006CHAT68QA_ADMIN-HINEBA", InsertionText: "SPEC006CHAT68QA_ADMIN-HINEBA" } ||
            role.EntityId == Guid.Empty)
            throw new Exception("A raw SCREEN_ROLE row must use its accredited application scope for the ROLE selection label without requiring an intent application.");
        if (JsonSerializer.Serialize(implicitScope.Groups) != JsonSerializer.Serialize(explicitScope.Groups) ||
            implicitScope.Heading != explicitScope.Heading || implicitScope.Kind != explicitScope.Kind ||
            fragment.Text != implicitScope.Groups!.Single().Items.Single())
            throw new Exception("Role selection metadata must not replace the original response/list text.");
        var after = JsonSerializer.Deserialize<RagChatPresentation>(JsonSerializer.Serialize(implicitScope))!;
        var reopened = after.SelectableContent!.Groups!.Single().Items.Single().Single().Entity!;
        if (reopened.EntityId != role.EntityId || reopened.DisplayLabel != role.DisplayLabel || reopened.InsertionText != role.InsertionText)
            throw new Exception("History roundtrip must preserve the corrected ROLE label and its existing opaque ID.");
    }

    public static void RoleLabelEnrichmentPreservesExistingOpaqueId()
    {
        var draft = typeof(RagMarVirtualController).GetMethod("CreateDraft", Flags)!.Invoke(null,
            [0, 0, RawRow, false, RagChatEntityType.ROLE, "Original response text", Intent, "Original response text"])!;
        var approvedId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var identifiers = new Dictionary<(RagChatEntityType Type, string Scope, string Identity), Guid>
        {
            [(RagChatEntityType.ROLE, string.Empty, RoleId)] = approvedId
        };
        var reference = (RagChatEntityReference)typeof(RagMarVirtualController).GetMethod("CreateReference", Flags)!
            .Invoke(null, [draft, identifiers])!;
        if (reference.EntityId != approvedId || identifiers.Count != 1 ||
            reference.DisplayLabel != "SPEC006CHAT68QA_ADMIN-HINEBA" || reference.InsertionText != reference.DisplayLabel)
            throw new Exception("ROLE label enrichment must reuse the already assigned opaque ID and must not allocate another identity.");
    }
}
