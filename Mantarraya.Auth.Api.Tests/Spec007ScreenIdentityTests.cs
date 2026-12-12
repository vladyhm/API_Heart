using System.Reflection;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Models.RagMarVirtual;

public static class Spec007ScreenIdentityTests
{
    private static (IReadOnlyList<RagExplorerRow> Rows, string? Clarification) Validate(
        string screen, IReadOnlyList<RagExplorerRow> rows, string? application = null)
    {
        var intent = new RagChatIntent("query", null, screen, null)
        {
            RelationCode = "SCREEN_ROLE", DirectionCode = "LEFT_TO_RIGHT",
            SourceEntityType = RagChatEntityType.SCREEN, OutputEntityType = RagChatEntityType.ROLE,
            ApplicationQuery = application
        };
        var method = typeof(RagMarVirtualController).GetMethod("ValidateExplicitOrigin", BindingFlags.NonPublic | BindingFlags.Static)!;
        var result = method.Invoke(null, [intent, rows])!;
        return ((IReadOnlyList<RagExplorerRow>)result.GetType().GetProperty("Rows")!.GetValue(result)!,
            (string?)result.GetType().GetProperty("Clarification")!.GetValue(result));
    }

    public static void ApplicationMetadataIsNotScreenIdentity()
    {
        var row = new RagExplorerRow("SPEC006CHAT68QA Screen HINEBA", "SPEC006CHAT68QA_SCREEN", "QA_ROLE", "QA_ROLE",
            "Activa", "Definido", "HINEBA", null, leftIdentity: "synthetic-screen-a", appName: "HINEBA");
        foreach (var application in new string?[] { null, "HINEBA" })
        {
            var result = Validate("HINEBA", [row], application);
            if (string.IsNullOrWhiteSpace(result.Clarification))
                throw new Exception("An application code in Detail must not validate a partially matching screen title as an exact screen origin.");
        }
    }

    public static void ExactScreenCodeOrTitleRemainValid()
    {
        var row = new RagExplorerRow("Pantalla sintética QA", "QA_SCREEN_EXACT", "QA_ROLE", "QA_ROLE",
            "Activa", "Definido", "QA_APP", null, leftIdentity: "synthetic-screen-a", appName: "QA_APP");
        foreach (var token in new[] { "QA_SCREEN_EXACT", "Pantalla sintética QA" })
        {
            var result = Validate(token, [row], "QA_APP");
            if (result.Clarification is not null || result.Rows.Count != 1 || !ReferenceEquals(result.Rows[0], row))
                throw new Exception("An exact screen code or title with the requested application must remain valid.");
        }
    }

    public static void ScreenHomonymsStillRequireApplication()
    {
        var first = new RagExplorerRow("Pantalla QA compartida", "QA_SCREEN", "QA_ROLE_A", "QA_ROLE_A",
            "Activa", "Definido", "QA_APP_A", null, leftIdentity: "synthetic-screen-a", appName: "QA_APP_A");
        var second = new RagExplorerRow("Pantalla QA compartida", "QA_SCREEN", "QA_ROLE_B", "QA_ROLE_B",
            "Activa", "Definido", "QA_APP_B", null, leftIdentity: "synthetic-screen-b", appName: "QA_APP_B");
        var ambiguous = Validate("QA_SCREEN", [first, second]);
        if (string.IsNullOrWhiteSpace(ambiguous.Clarification))
            throw new Exception("Exact screen homonyms across applications must still require clarification.");
        var scoped = Validate("QA_SCREEN", [first, second], "QA_APP_A");
        if (scoped.Clarification is not null || scoped.Rows.Count != 1 || !ReferenceEquals(scoped.Rows[0], first))
            throw new Exception("An explicit application must select only its exact screen and associated roles.");
    }

    public static void RawScreenHomonymsRequireApplication()
    {
        // Exact eight-column shape from Chat_ExploreAccess: no synthetic identity or AppName.
        var first = new RagExplorerRow("Pantalla QA compartida", "QA_SCREEN", "QA_ROLE_A", "QA_ROLE_A",
            "Activa", "Definido", "QA_APP_A", null);
        var second = new RagExplorerRow("Pantalla QA compartida", "QA_SCREEN", "QA_ROLE_B", "QA_ROLE_B",
            "Activa", "Definido", "QA_APP_B", null);
        foreach (var token in new[] { "QA_SCREEN", "Pantalla QA compartida" })
        {
            var result = Validate(token, [first, second]);
            if (string.IsNullOrWhiteSpace(result.Clarification) || !result.Clarification.Contains("aplicación", StringComparison.OrdinalIgnoreCase))
                throw new Exception("Raw SQL rows with the same screen code/title in different applications must ask for the application.");
        }
    }

    public static void RawScreenScopeKeepsOnlyItsRoleSet()
    {
        var first = new RagExplorerRow("Pantalla QA de A", "QA_SCREEN", "QA_ROLE_A1", "QA_ROLE_A1",
            "Activa", "Definido", "QA_APP_A", null);
        var firstOtherRole = new RagExplorerRow("Pantalla QA de A", "QA_SCREEN", "QA_ROLE_A2", "QA_ROLE_A2",
            "Activa", "Definido", "QA_APP_A", null);
        var second = new RagExplorerRow("Pantalla QA de B", "QA_SCREEN", "QA_ROLE_B", "QA_ROLE_B",
            "Activa", "Definido", "QA_APP_B", null);
        var all = new[] { first, firstOtherRole, second };
        foreach (var pair in new[] { ("QA_APP_A", 2), ("QA_APP_B", 1) })
        {
            var scoped = Validate("QA_SCREEN", all, pair.Item1);
            if (scoped.Clarification is not null || scoped.Rows.Count != pair.Item2 || scoped.Rows.Any(row => row.Detail != pair.Item1))
                throw new Exception("Explicit application must retain its complete role set without mixing raw screen homonyms.");
        }
        var oneScope = Validate("QA_SCREEN", [first, firstOtherRole]);
        if (oneScope.Clarification is not null || oneScope.Rows.Count != 2)
            throw new Exception("Several roles on one raw screen in one application must not become several screen identities.");
        var exactTitle = Validate("Pantalla QA de A", all);
        if (exactTitle.Clarification is not null || exactTitle.Rows.Count != 2 || exactTitle.Rows.Any(row => row.Detail != "QA_APP_A"))
            throw new Exception("An exact unique screen title must keep only the matching screen's complete role set.");
    }
}
