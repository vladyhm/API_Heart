using System.Reflection;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Mantarraya.Auth.Api.Services;

internal static class RagMarVirtualExplorerTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("SPEC005 followup Roles retains selected user without Foundry classification", RolesFollowupRetainsUser),
        ("SPEC005 Faro screens clarification preserves application and accepts username", FaroScreensClarification),
        ("SPEC010 application filters resolve dynamically for new catalog names", DynamicApplicationFiltersResolve),
        ("SPEC010 role and user query phrases accept all registered verbs", DynamicRoleAndUserListingVerbsResolve),
        ("SPEC007 historical and canonical query pairs preserve deterministic intent without remote calls", Spec007QueryRegressionPairsStaySafe),
        ("SPEC005 followup Pantallas on a user resolves effective screens", ScreensFollowupResolvesVisibleScreens),
        ("SPEC005 entity choice refines stored relation without Foundry classification", EntitySelectionUsesContext),
        ("SPEC005 followup expired context requires a new selection", ExpiredContextIsIgnored),
        ("SPEC006 case04 bare user-name followup preserves subject and application context", Case04NamedUserFollowupPreservesContext),
        ("SPEC006 scoped application user list finishes without clarification while unscoped list asks", ApplicationUserListClarificationDependsOnScope),
        ("SPEC005 all-applications list clears only a generic model filter", AllApplicationsListClearsGenericFilter),
        ("SPEC005 presentation groups by identity, separates states and filters technical detail", PresentationUsesSafeGrouping),
        ("SPEC005 named lookup ignores connector de and asks which account", NamedUserLookupIgnoresConnector),
        ("SPEC005 role lookup keeps email and canonicalizes El Faro", RoleLookupParsesEmailAndApplication),
        ("SPEC005 role description query is resolved as a role and presented by application", RoleDescriptionQueryIsResolvedAndPresented),
        ("SPEC006 role searches preserve screen/application scope", RoleQueriesResolveDeterministically),
        ("SPEC006 full chat resolver preserves role/app/screen intents and safe diagnostic handling", FullChat68PhrasesResolveDeterministically),
        ("SPEC006 Chat68 failed queries preserve directed filters and typed followups", Chat68FailedQueriesResolveDeterministically),
        ("SPEC006 application user and role listings resolve deterministically", ApplicationUserAndRoleListingsResolveDeterministically),
        ("SPEC006 T077 case66 ambiguous user access asks clarification before catalog access", T077Case66Clarifies),
        ("SPEC006 T077 case67 clarifies and retains HINEBA filter", T077Case67ClarifiesAndRetainsFilter),
        ("SPEC006 T077 explicit HINEBA membership remains APPLICATION_USER left-to-right", T077ExplicitMembershipRemainsAvailable),
        ("SPEC006 T077 case68 visibility diagnosis remains out of scope", T077Case68RemainsOutOfScope),
        ("SPEC006 Chat68 targeted fix13 intents remain deterministic", Chat68TargetedFix13IntentsResolveDeterministically),
        ("SPEC006 Chat68 cases 09/10 resolve both homonym forms and map each USER email by resolved identity", Chat68UserApplicationHomonymsResolveByIdentity),
        ("SPEC006 case50 explicit USER email resolves enabled applications and retains user context", Case50ExplicitUserApplicationsFrame),
        ("SPEC006 case62 application-screen clarification resumes with the selected application", Case62ApplicationScreenClarificationResumes),
        ("SPEC006 homonym clarification provides email-only selectable user references", HomonymClarificationProvidesSelectableUsers),
        ("SPEC006 Q011 role-user results display and insert email-only with USER identity", RoleUserResultsUseEmailOnlyReferences),
        ("SPEC006 Q011 ROLE_USER right-to-left group header keeps response text and exposes email-only USER reference", RoleUserRightToLeftGroupHeaderUsesEmailOnlyReference),
        ("SPEC006 Q011 application-user results display and insert email-only with USER identity", ApplicationUserResultsUseEmailOnlyReferences),
        ("SPEC006 Q022 common relation grammar maps 17 request forms across all 13 directed operations", Q022RelationGrammarMatrix),
        ("SPEC006 Q022 common list grammar maps 17 request forms across all six global catalogs", Q022GlobalListingMatrix),
        ("SPEC006 Q022 relation grammar preserves exact anchors, app filters, and rejects unsupported pairs", Q022RelationGrammarSafety),
        ("SPEC006 Q022 selected-chip relation frames preserve direction and both explicit filters", Q022SelectedChipRelationFrames),
        ("SPEC006 Q022 role-by-user keeps the original identifier span and casing", Q022PreservesOriginalIdentifierCase),
        ("SPEC005 named user search preserves filter and asks to resolve homonyms", NamedUserSearchPreservesFilterAndAsksToResolveHomonyms),
        ("SPEC006 singular trae user searches are deterministic and preserve filters without changing plural listing", T078SingularUserSearchVerbsResolveDirectly),
        ("SPEC006 T078 agent retry calls the catalog once, returns synthetic rows, and preserves technical failures", T078AgentRetryIsSingleAndPreservesFailure),
        ("SPEC005 explicit user contact questions resolve email and phone without Foundry", UserContactQuestionsResolveDeterministically),
        ("SPEC005 contact presentation distinguishes accounts and omits missing values", UserContactPresentationIsAccountSpecific)
    ];

    private static void Q022RelationGrammarMatrix()
    {
        var operations = new (RagChatEntityType Source, RagChatEntityType Target, string Relation, string Direction)[]
        {
            (RagChatEntityType.COMPANY, RagChatEntityType.APPLICATION, "COMPANY_APPLICATION", "LEFT_TO_RIGHT"),
            (RagChatEntityType.APPLICATION, RagChatEntityType.COMPANY, "COMPANY_APPLICATION", "RIGHT_TO_LEFT"),
            (RagChatEntityType.APPLICATION, RagChatEntityType.SCREEN, "APPLICATION_SCREEN", "LEFT_TO_RIGHT"),
            (RagChatEntityType.SCREEN, RagChatEntityType.APPLICATION, "APPLICATION_SCREEN", "RIGHT_TO_LEFT"),
            (RagChatEntityType.SCREEN, RagChatEntityType.ROLE, "SCREEN_ROLE", "LEFT_TO_RIGHT"),
            (RagChatEntityType.ROLE, RagChatEntityType.SCREEN, "SCREEN_ROLE", "RIGHT_TO_LEFT"),
            (RagChatEntityType.ROLE, RagChatEntityType.USER, "ROLE_USER", "LEFT_TO_RIGHT"),
            (RagChatEntityType.USER, RagChatEntityType.ROLE, "ROLE_USER", "RIGHT_TO_LEFT"),
            (RagChatEntityType.APPLICATION, RagChatEntityType.USER, "APPLICATION_USER", "LEFT_TO_RIGHT"),
            (RagChatEntityType.USER, RagChatEntityType.APPLICATION, "APPLICATION_USER", "RIGHT_TO_LEFT"),
            (RagChatEntityType.USER, RagChatEntityType.DEVICE, "USER_DEVICE", "LEFT_TO_RIGHT"),
            (RagChatEntityType.USER, RagChatEntityType.SCREEN, "USER_VISIBLE_SCREENS", "LEFT_TO_RIGHT")
        };
        var forms = new[]
        {
            "Dame {target} de {source} QA-Registro-42",
            "Tráeme {target} de {source} QA-Registro-42",
            "Traime {target} de {source} QA-Registro-42",
            "Dime {target} de {source} QA-Registro-42",
            "Pásame {target} de {source} QA-Registro-42",
            "Muéstrame {target} de {source} QA-Registro-42",
            "Enséñame {target} de {source} QA-Registro-42",
            "Lístame {target} de {source} QA-Registro-42",
            "Enumérame {target} de {source} QA-Registro-42",
            "Quiero ver {target} de {source} QA-Registro-42",
            "¿Qué {target} de {source} QA-Registro-42 tenemos?",
            "¿Cuáles son {target} de {source} QA-Registro-42?",
            "¿Con qué {target} cuenta el {source} QA-Registro-42?",
            "Lista de {target} de {source} QA-Registro-42",
            "Catálogo de {target} de {source} QA-Registro-42",
            "{target} disponibles de {source} QA-Registro-42",
            "{target} de {source} QA-Registro-42"
        };
        var count = 0;
        foreach (var operation in operations)
        foreach (var form in forms)
        foreach (var targetAlias in RagChatCatalogLanguage.For(operation.Target).SingularAliases.Concat(RagChatCatalogLanguage.For(operation.Target).PluralAliases))
        foreach (var sourceAlias in RagChatCatalogLanguage.For(operation.Source).SingularAliases.Concat(RagChatCatalogLanguage.For(operation.Source).PluralAliases))
        {
            var question = form.Replace("{target}", targetAlias, StringComparison.Ordinal)
                .Replace("{source}", sourceAlias, StringComparison.Ordinal) +
                (operation.Relation is "ROLE_USER" or "USER_VISIBLE_SCREENS" ? " en la aplicación QA-APP" : string.Empty);
            var intent = ResolveCatalogQuestion(question, null);
            if (intent is null || intent.RelationCode != operation.Relation || intent.DirectionCode != operation.Direction ||
                intent.CatalogEntityType is not null || intent.OutputEntityType != operation.Target || intent.SourceEntityType != operation.Source ||
                intent.ListEntityOnly || intent.NeedsClarification || !HasExactOriginFilter(intent, operation))
            {
                var normalized = RagChatCatalogLanguage.Normalize(question);
                var lead = typeof(RagChatCatalogLanguage).GetMethod("HasCatalogLead", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, [normalized]);
                var mentions = typeof(RagChatCatalogLanguage).GetMethod("FindMentions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, [normalized]);
                var mentionDetails = string.Join(";", ((System.Collections.IEnumerable)mentions!).Cast<object>().Select(item => item.ToString()));
                throw new Exception($"Q022 relation grammar mismatch for '{question}': got {intent?.RelationCode}/{intent?.DirectionCode}, output={intent?.OutputEntityType}, source={intent?.SourceEntityType}, subject='{intent?.SubjectQuery}', company='{intent?.CompanyQuery}', application='{intent?.ApplicationQuery}', clarify={intent?.NeedsClarification}, lead={lead}, mentions={mentionDetails}.");
            }
            if (operation.Relation is "ROLE_USER" or "USER_VISIBLE_SCREENS" && intent.ApplicationQuery != "QA-APP")
                throw new Exception("Q023 did not preserve the mandatory application filter: " + question);
            count++;
        }
        if (count < operations.Length * forms.Length) throw new Exception("Q023 did not cover the complete relation grammar matrix.");
    }

    private static bool HasExactOriginFilter(RagChatIntent intent, (RagChatEntityType Source, RagChatEntityType Target, string Relation, string Direction) operation)
    {
        var expected = "QA-Registro-42";
        return operation.Relation switch
        {
            "COMPANY_APPLICATION" when operation.Direction == "LEFT_TO_RIGHT" => intent.CompanyQuery == expected,
            "COMPANY_APPLICATION" => intent.ApplicationQuery == expected,
            "APPLICATION_SCREEN" when operation.Direction == "LEFT_TO_RIGHT" => intent.ApplicationQuery == expected,
            "APPLICATION_SCREEN" => intent.SubjectQuery == expected,
            "APPLICATION_USER" when operation.Direction == "LEFT_TO_RIGHT" => intent.ApplicationQuery == expected,
            "APPLICATION_USER" => intent.SubjectQuery == expected,
            _ => intent.SubjectQuery == expected
        };
    }

    private static void Q022GlobalListingMatrix()
    {
        var forms = new[]
        {
            "Dame {entity}", "Tráeme {entity}", "Traime {entity}", "Dime {entity}",
            "Pásame {entity}", "Muéstrame {entity}", "Enséñame {entity}", "Lístame {entity}",
            "Enumérame {entity}", "Quiero ver {entity}", "¿Qué {entity} tenemos?",
            "¿Cuáles son {entity}?", "¿Con qué {entity} contamos?", "Lista de {entity}",
            "Catálogo de {entity}", "{entity} disponibles", "{entity}"
        };
        var count = 0;
        foreach (var entity in RagChatCatalogLanguage.Entities)
        foreach (var form in forms)
        foreach (var alias in form == "{entity}" ? entity.PluralAliases : entity.SingularAliases.Concat(entity.PluralAliases))
        {
            var question = form.Replace("{entity}", alias, StringComparison.Ordinal);
            var parsed = RagChatCatalogLanguage.Parse(question);
            var expectedExplicit = form != "{entity}";
            if (parsed is null || parsed.Entity.Type != entity.Type || parsed.IsExplicit != expectedExplicit)
                throw new Exception($"Q022 global listing mismatch for '{question}'.");
            var intent = ResolveCatalogQuestion(question, null);
            if (intent is null || intent.CatalogEntityType != entity.Type || !intent.ListEntityOnly ||
                intent.SubjectQuery is not null || intent.CompanyQuery is not null || intent.ApplicationQuery is not null)
                throw new Exception($"Q022 resolver did not create an unfiltered global list for '{question}'.");
            count++;
        }
        var expectedCount = RagChatCatalogLanguage.Entities.Sum(entity =>
            16 * (entity.SingularAliases.Length + entity.PluralAliases.Length) + entity.PluralAliases.Length);
        if (count != expectedCount)
            throw new Exception("Q022 did not cover the full global pattern/alias matrix.");
        if (RagChatCatalogLanguage.Parse("permisos") is not null)
            throw new Exception("The word permisos must not alias roles.");
    }

    private static void Q022RelationGrammarSafety()
    {
        var context = new RagChatContext("ROLE_USER", "RIGHT_TO_LEFT", "previous.user@example.test", null, "HINEBA", false, DateTime.UtcNow.AddMinutes(2));
        var globalWithContext = ResolveCatalogQuestion("Dame todos los roles", context);
        if (globalWithContext is not { CatalogEntityType: RagChatEntityType.ROLE, ListEntityOnly: true, SubjectQuery: null, ApplicationQuery: null })
            throw new Exception("An explicit global listing inherited filters from the selected user.");
        var followup = Resolve("Roles", context);
        if (followup is not { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "previous.user@example.test", ApplicationQuery: "HINEBA", ListEntityOnly: false })
            throw new Exception("Bare Roles should preserve the approved selected-user follow-up.");
        var explicitRelation = ResolveCatalogQuestion("Dame las aplicaciones de la compañía QA-HINEBA Soluciones", context);
        if (explicitRelation is not { RelationCode: "COMPANY_APPLICATION", DirectionCode: "LEFT_TO_RIGHT", CompanyQuery: "QA-HINEBA Soluciones", ApplicationQuery: null })
            throw new Exception("An explicit source filter was replaced by the selected-user context.");

        var roleUser = RagChatCatalogLanguage.ParseRelation("Pásame los roles del usuario QA.Mail+Turnno@example.test en la aplicación TURNNO");
        if (roleUser is not { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "QA.Mail+Turnno@example.test", ApplicationQuery: "TURNNO", OutputEntityType: RagChatEntityType.ROLE, SourceEntityType: RagChatEntityType.USER })
            throw new Exception("Q022 lost the exact user or application filter.");

        var screenRoles = RagChatCatalogLanguage.ParseRelation("Dime roles de la pantalla Consulta Catálogo en la aplicación HINEBA");
        if (screenRoles is not { RelationCode: "SCREEN_ROLE", DirectionCode: "LEFT_TO_RIGHT", SubjectQuery: "Consulta Catálogo", ApplicationQuery: "HINEBA" })
            throw new Exception("Q022 changed a literal screen name in the filter.");

        var screenApplications = RagChatCatalogLanguage.ParseRelation("Dime aplicaciones de la pantalla Consulta Catálogo en la aplicación HINEBA");
        if (screenApplications is not { RelationCode: "APPLICATION_SCREEN", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "Consulta Catálogo", ApplicationQuery: "HINEBA" })
            throw new Exception("Q022 must retain an application filter that disambiguates a screen origin.");

        var accentedScreenApplications = RagChatCatalogLanguage.ParseRelation("¿Qué aplicaciones de vistas QA-Screen-42 tenemos en la aplicación QA-APP_A?");
        if (accentedScreenApplications is not { RelationCode: "APPLICATION_SCREEN", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "QA-Screen-42", ApplicationQuery: "QA-APP_A" })
            throw new Exception($"Q022 lost a literal source or application filter after an accented lead: {accentedScreenApplications?.SubjectQuery}/{accentedScreenApplications?.ApplicationQuery}.");
        var decomposedAccentScreenApplications = RagChatCatalogLanguage.ParseRelation("¿Que\u0301 aplicaciones de vistas QA-Screen-42 tenemos en la aplicacio\u0301n QA-APP_A?");
        if (decomposedAccentScreenApplications is not { RelationCode: "APPLICATION_SCREEN", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "QA-Screen-42", ApplicationQuery: "QA-APP_A" })
            throw new Exception($"Q022 did not preserve filters when accents were Unicode-decomposed: {decomposedAccentScreenApplications?.SubjectQuery}/{decomposedAccentScreenApplications?.ApplicationQuery}.");

        var missingAnchor = RagChatCatalogLanguage.ParseRelation("Dame aplicaciones de la compañía");
        if (missingAnchor is not { NeedsClarification: true, RelationCode: "COMPANY_APPLICATION", SubjectQuery: null })
            throw new Exception("Q022 should ask for the missing source anchor without querying.");

        var noRoleAlias = RagChatCatalogLanguage.ParseRelation("Dame permisos de la aplicación QA");
        if (noRoleAlias is not null)
            throw new Exception("Q022 must not treat permissions as a role alias.");

        var partial = RagChatCatalogLanguage.ParseRelation("Dame roles del usuarioso QA");
        if (partial is not null) throw new Exception("Q022 matched an entity alias as a partial word.");
        if (RagChatCatalogLanguage.ParseRelation("Dame roles de qa.app+HINEBA@example.test") is not null)
            throw new Exception("An alias-like email fragment was treated as an application entity.");

        var sourceIntent = new RagChatIntent("query", null, "Carlos", null)
        {
            RelationCode = "ROLE_USER", DirectionCode = "RIGHT_TO_LEFT", OutputEntityType = RagChatEntityType.ROLE,
            SourceEntityType = RagChatEntityType.USER
        };
        var fuzzyRows = new[]
        {
            new RagExplorerRow("Carlos Alberto", "carlos.alberto", "ADMIN", "role-id", "Activa", "Activa", "ELFARO", null, "user-1")
        };
        var fuzzy = ValidateOrigin(sourceIntent, fuzzyRows);
        if (fuzzy.Clarification is null || fuzzy.Rows.Count != 1)
            throw new Exception("A partial match on a different user must ask for clarification without returning the role as an exact result.");
        var exactRows = new[]
        {
            new RagExplorerRow("Carlos", "carlos", "ADMIN", "role-id", "Activa", "Activa", "ELFARO", null, "user-2")
        };
        if (ValidateOrigin(sourceIntent, exactRows) is not { Clarification: null, Rows.Count: 1 })
            throw new Exception("An exact source record should remain eligible for the existing catalog result.");

        var wrongApp = new[]
        {
            new RagExplorerRow("QA screen", "QA_SCREEN", "ADMIN", "role-id", "Activa", null, "HINEBA", null, "screen-1")
        };
        var screenIntent = new RagChatIntent("query", null, "QA screen", null)
        {
            RelationCode = "SCREEN_ROLE", DirectionCode = "LEFT_TO_RIGHT", OutputEntityType = RagChatEntityType.ROLE,
            SourceEntityType = RagChatEntityType.SCREEN, ApplicationQuery = "TURNNO"
        };
        if (ValidateOrigin(screenIntent, wrongApp).Clarification is null)
            throw new Exception("A partial/cross-application screen result must not be accepted.");

        if (RagChatCatalogLanguage.Parse("Dame todos los roles") is not { IsExplicit: true, Entity.Type: RagChatEntityType.ROLE } ||
            RagChatCatalogLanguage.Parse("roles") is not { IsExplicit: false, Entity.Type: RagChatEntityType.ROLE })
            throw new Exception("Q022 changed explicit-global vs follow-up semantics.");
    }

    private static void Q022SelectedChipRelationFrames()
    {
        var applicationsForCompany = ResolveCatalogQuestion(
            "¿Qué aplicaciones están habilitadas para SPEC006CHAT68QA Company?", null);
        if (applicationsForCompany is not { RelationCode: "COMPANY_APPLICATION", DirectionCode: "LEFT_TO_RIGHT", CompanyQuery: "SPEC006CHAT68QA Company" })
            throw new Exception($"Case40 selected-company frame lost its operation/filter: {applicationsForCompany?.RelationCode}/{applicationsForCompany?.DirectionCode}/{applicationsForCompany?.CompanyQuery}.");

        var companiesForApplication = ResolveCatalogQuestion(
            "¿En qué compañías está habilitada la aplicación SPEC006CHAT68QA App A?", null);
        if (companiesForApplication is not { RelationCode: "COMPANY_APPLICATION", DirectionCode: "RIGHT_TO_LEFT", ApplicationQuery: "SPEC006CHAT68QA App A" })
            throw new Exception($"Case41 selected-application frame lost its operation/filter: {companiesForApplication?.RelationCode}/{companiesForApplication?.DirectionCode}/{companiesForApplication?.ApplicationQuery}.");

        var companiesForApplicationVerb = ResolveCatalogQuestion(
            "Dime las compañías habilitadas para la aplicación SPEC006CHAT68QA App A", null);
        if (companiesForApplicationVerb is not { RelationCode: "COMPANY_APPLICATION", DirectionCode: "RIGHT_TO_LEFT", ApplicationQuery: "SPEC006CHAT68QA App A" })
            throw new Exception("A verb variant changed the company-by-application operation or filter.");

        var usersForRole = ResolveCatalogQuestion(
            "¿Qué usuarios tienen SPEC006CHAT68QA_ADMIN en la aplicación SPEC006CHAT68QA_APP_A?", null);
        if (usersForRole is not { RelationCode: "ROLE_USER", DirectionCode: "LEFT_TO_RIGHT", SubjectQuery: "SPEC006CHAT68QA_ADMIN", ApplicationQuery: "SPEC006CHAT68QA_APP_A" })
            throw new Exception($"Case48 selected-role frame lost the role-user operation or filter: {usersForRole?.RelationCode}/{usersForRole?.DirectionCode}/{usersForRole?.SubjectQuery}/{usersForRole?.ApplicationQuery}.");

        var roleChip = ResolveCatalogQuestion(
            "¿Qué usuarios tienen SPEC006CHAT68QA_ADMIN-SPEC006CHAT68QA_APP_A en la aplicación SPEC006CHAT68QA_APP_A?", null);
        if (roleChip is not { RelationCode: "ROLE_USER", DirectionCode: "LEFT_TO_RIGHT", SubjectQuery: "SPEC006CHAT68QA_ADMIN", ApplicationQuery: "SPEC006CHAT68QA_APP_A" })
            throw new Exception($"Case48 selected role chip was not separated from its matching app suffix: {roleChip?.RelationCode}/{roleChip?.DirectionCode}/{roleChip?.SubjectQuery}/{roleChip?.ApplicationQuery}.");

        var roleChipWithDisplayNameFilter = ResolveCatalogQuestion(
            "¿Qué usuarios tienen SPEC006CHAT68QA_ADMIN-SPEC006CHAT68QA_APP_A en la aplicación SPEC006CHAT68QA App A?", null);
        if (roleChipWithDisplayNameFilter is not { RelationCode: "ROLE_USER", DirectionCode: "LEFT_TO_RIGHT", SubjectQuery: "SPEC006CHAT68QA_ADMIN", ApplicationQuery: "SPEC006CHAT68QA App A" })
            throw new Exception($"Case48 role code suffix did not match the same selected application's display name: {roleChipWithDisplayNameFilter?.RelationCode}/{roleChipWithDisplayNameFilter?.DirectionCode}/{roleChipWithDisplayNameFilter?.SubjectQuery}/{roleChipWithDisplayNameFilter?.ApplicationQuery}.");
    }

    private static void Q022PreservesOriginalIdentifierCase()
    {
        var codedUser = ResolveCatalogQuestion(
            "Dame roles de usuario QA-Registro-42 en la aplicación QA-APP", null);
        if (codedUser is not { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "QA-Registro-42", ApplicationQuery: "QA-APP" })
            throw new Exception($"Q022 changed the original code span/case: {codedUser?.SubjectQuery}/{codedUser?.ApplicationQuery}.");

        const string email = "QA.User+Chat68@example.test";
        var emailUser = ResolveCatalogQuestion(
            $"Pásame los roles del usuario {email} en la aplicación QA-APP", null);
        if (emailUser is not { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: email, ApplicationQuery: "QA-APP" })
            throw new Exception($"Q022 changed the original email span/case: {emailUser?.SubjectQuery}/{emailUser?.ApplicationQuery}.");
    }

    private static (IReadOnlyList<RagExplorerRow> Rows, string? Clarification) ValidateOrigin(RagChatIntent intent, IReadOnlyList<RagExplorerRow> rows)
    {
        var method = typeof(RagMarVirtualController).GetMethod("ValidateExplicitOrigin", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            ?? throw new Exception("Explicit origin validator was not found.");
        var result = method.Invoke(null, [intent, rows]) ?? throw new Exception("Origin validation returned no result.");
        var type = result.GetType();
        return ((IReadOnlyList<RagExplorerRow>)type.GetProperty("Rows")!.GetValue(result)!,
            (string?)type.GetProperty("Clarification")!.GetValue(result));
    }

    private static void FaroScreensClarification()
    {
        var controller = typeof(RagMarVirtualController);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var resolve = controller.GetMethod("TryResolveApplicationScreensQuestion", flags)!;
        var clarify = controller.GetMethod("Clarification", flags)!;

        foreach (var app in new[] { "E FARO", "ELFARO", "El Faro" })
        {
            var question = $"Muéstrame las pantallas de {app} a las cuales tiene acceso";
            var intent = (RagChatIntent?)resolve.Invoke(null, [question]);
            if (intent is not { RelationCode: "USER_VISIBLE_SCREENS", ApplicationQuery: "ELFARO", SubjectQuery: null, NeedsClarification: true })
                throw new Exception("An access request without a user must ask for clarification.");
            var answer = (string?)clarify.Invoke(null, [intent]);
            if (answer is null || !answer.Contains("¿De qué usuario") || !answer.Contains("ELFARO"))
                throw new Exception("Clarification must ask for the missing user and name the application.");

            var context = new RagChatContext(intent.RelationCode, intent.DirectionCode, null, null, intent.ApplicationQuery, false, DateTime.UtcNow.AddMinutes(2));
            var followUp = Resolve("ana.qa@example.test", context);
            if (followUp is not { RelationCode: "USER_VISIBLE_SCREENS", ApplicationQuery: "ELFARO", SubjectQuery: "ana.qa@example.test", NeedsClarification: false })
                throw new Exception("The username must complete the existing application query.");
        }

        foreach (var question in new[] { "que pantallas tiene revancha", "¿Qué pantallas tiene REVANNCHA?", "Muéstrame las pantallas de REVANNCHA" })
        {
            var app = (RagChatIntent?)resolve.Invoke(null, [question]);
            if (app is not { RelationCode: "APPLICATION_SCREEN", DirectionCode: "LEFT_TO_RIGHT",
                ApplicationQuery: "REVANNCHA", SubjectQuery: null, NeedsClarification: false })
                throw new Exception("Expected the REVANNCHA application catalog without a user filter.");
        }

        if (resolve.Invoke(null, ["¿Qué pantallas tiene Ana en REVANNCHA?"]) is not null)
            throw new Exception("An explicit user query must remain eligible for effective-screen classification.");

        var catalog = (RagChatIntent?)resolve.Invoke(null, ["Muéstrame las pantallas de ELFARO"]);
        if (catalog is not { RelationCode: "APPLICATION_SCREEN", ApplicationQuery: "ELFARO", NeedsClarification: false })
            throw new Exception("An application catalog request must continue to work without a username.");

        foreach (var question in new[] { "lista las pantallas de TURNNO", "dime las pantallas de TURNNO", "Buscar las pantallas de la aplicación TURNNO" })
        {
            var turnno = (RagChatIntent?)resolve.Invoke(null, [question]);
            if (turnno is not { RelationCode: "APPLICATION_SCREEN", DirectionCode: "LEFT_TO_RIGHT",
                ApplicationQuery: "TURNNO", OutputEntityType: RagChatEntityType.SCREEN, NeedsClarification: false })
                throw new Exception("Canonical and reported TURNNO screen-list phrasing must resolve deterministically to the same application filter.");
        }

        var rutto = (RagChatIntent?)resolve.Invoke(null, ["Busca las pantallas de la aplicación RUTTO"]);
        if (rutto is not { RelationCode: "APPLICATION_SCREEN", DirectionCode: "LEFT_TO_RIGHT",
            ApplicationQuery: "RUTTO", OutputEntityType: RagChatEntityType.SCREEN, NeedsClarification: false })
            throw new Exception("An explicit application qualifier must preserve an unlisted application filter.");

        var namedApplication = (RagChatIntent?)resolve.Invoke(null, ["Busca las pantallas de la aplicación Transportes El Minero"]);
        if (namedApplication is not { RelationCode: "APPLICATION_SCREEN", ApplicationQuery: "TRANSPORTES EL MINERO" })
            throw new Exception("An explicit application qualifier must preserve a multiword application name as the exact filter.");

        foreach (var question in new[]
        {
            "Dame las pantallas de RUTTO WEB",
            "traime las pantallas de RUTTO WEB",
            "traeme las pantallas de RUTTO WEB",
            "Busca las pantallas de RUTTO WEB"
        })
        {
            var namedScreenList = (RagChatIntent?)resolve.Invoke(null, [question]);
            if (namedScreenList is not { RelationCode: "APPLICATION_SCREEN", DirectionCode: "LEFT_TO_RIGHT",
                ApplicationQuery: "RUTTO WEB", OutputEntityType: RagChatEntityType.SCREEN, NeedsClarification: false })
                throw new Exception($"A multiword application name must resolve from the screen phrase: {question}");
        }

        var unlistedSingleToken = (RagChatIntent?)resolve.Invoke(null, ["dame las pantallas de RUTTO"]);
        if (unlistedSingleToken is not { RelationCode: "APPLICATION_SCREEN", ApplicationQuery: "RUTTO", NeedsClarification: false })
            throw new Exception("An unlisted single-token application must resolve dynamically without a fixed application allowlist.");

        var companyResolver = controller.GetMethod("TryResolveCompanyApplicationsQuestion", flags)!;
        var companyApplications = (RagChatIntent?)companyResolver.Invoke(null, ["Busca las aplicaciones de Transportes El Minero"]);
        if (companyApplications is not { RelationCode: "COMPANY_APPLICATION", DirectionCode: "LEFT_TO_RIGHT",
            CompanyQuery: "transportes el minero", ApplicationQuery: null })
            throw new Exception("A company application query must preserve its explicit company filter.");

        var traime = (RagChatIntent?)companyResolver.Invoke(null, ["traime las aplicaciones de Transportes El Minero"]);
        if (traime is not { RelationCode: "COMPANY_APPLICATION", DirectionCode: "LEFT_TO_RIGHT",
            CompanyQuery: "transportes el minero", ApplicationQuery: null })
            throw new Exception("The traime alias must preserve the explicit company application filter.");
    }

    private static void DynamicApplicationFiltersResolve()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var resolve = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", flags)
            ?? throw new Exception("Deterministic chat resolver was not found.");
        const string newApplication = "Aplicación Nueva 2040";

        var screens = (RagChatIntent?)resolve.Invoke(null, [$"Dame las pantallas de la aplicación {newApplication}", null]);
        if (screens is not { RelationCode: "APPLICATION_SCREEN", ApplicationQuery: "APLICACIÓN NUEVA 2040", OutputEntityType: RagChatEntityType.SCREEN })
            throw new Exception("A new multiword application must resolve for its screen catalog without a known-code list.");

        var users = (RagChatIntent?)resolve.Invoke(null, [$"Dime los usuarios del rol OPERADOR en la aplicación {newApplication}", null]);
        if (users is not { RelationCode: "ROLE_USER", DirectionCode: "LEFT_TO_RIGHT", SubjectQuery: "OPERADOR", ApplicationQuery: "APLICACIÓN NUEVA 2040", OutputEntityType: RagChatEntityType.USER })
            throw new Exception($"A new multiword application must remain as the filter for users by role. Got {users?.RelationCode}/{users?.DirectionCode}/{users?.SubjectQuery}/{users?.ApplicationQuery}/{users?.OutputEntityType}.");

        var roleDescription = (RagChatIntent?)resolve.Invoke(null, [$"Dame la descripción del rol OPERADOR en la aplicación {newApplication}", null]);
        if (roleDescription is not { RelationCode: "ROLE_DESCRIPTION", ApplicationQuery: "Aplicación Nueva 2040" })
            throw new Exception("A new multiword application must remain as the role-description filter.");
    }

    private static void DynamicRoleAndUserListingVerbsResolve()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var resolver = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", flags)
            ?? throw new Exception("Deterministic chat resolver was not found.");
        var refine = typeof(RagMarVirtualController).GetMethod("RefineImplicitRoleSourceAsync", flags)
            ?? throw new Exception("Implicit role source resolver was not found.");
        const string applicationName = "Sistema Nuevo 2040";
        var application = new RagExplorerRow { LeftName = applicationName, LeftCode = "APP2040" };
        Task<IReadOnlyList<RagExplorerRow>> ListCatalog(RagChatEntityType entityType, CancellationToken _) =>
            Task.FromResult<IReadOnlyList<RagExplorerRow>>(entityType == RagChatEntityType.APPLICATION
                ? [application]
                : Array.Empty<RagExplorerRow>());

        foreach (var verb in RagChatCatalogLanguage.ListingVerbs)
        {
            var roleQuestion = $"{verb} los roles de {applicationName}";
            var roleIntent = (RagChatIntent?)resolver.Invoke(null, [roleQuestion, null]);
            if (roleIntent is null)
                throw new Exception($"Registered verb '{verb}' did not resolve an application role query.");
            var refinedRole = ((Task<RagChatIntent>)refine.Invoke(null,
                [roleQuestion, roleIntent, (Func<RagChatEntityType, CancellationToken, Task<IReadOnlyList<RagExplorerRow>>>)ListCatalog, CancellationToken.None])!)
                .GetAwaiter().GetResult();
            if (refinedRole.RelationCode != "APPLICATION_ROLE" || refinedRole.ApplicationQuery != "APP2040")
                throw new Exception($"Registered verb '{verb}' did not preserve the live application filter for roles. initial={roleIntent.RelationCode}/{roleIntent.ApplicationQuery}/{roleIntent.SubjectQuery}/{roleIntent.SourceEntityType}; refined={refinedRole.RelationCode}/{refinedRole.ApplicationQuery}/{refinedRole.SubjectQuery}/{refinedRole.SourceEntityType}.");

            var userQuestion = $"{verb} los usuarios de {applicationName}";
            var userIntent = (RagChatIntent?)resolver.Invoke(null, [userQuestion, null]);
            if (userIntent is not { RelationCode: "APPLICATION_USER", DirectionCode: "LEFT_TO_RIGHT",
                    ApplicationQuery: not null, ListEntityOnly: true } ||
                !string.Equals(userIntent.ApplicationQuery, applicationName, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"Registered verb '{verb}' did not preserve the application filter for users.");

            var screenQuestion = $"{verb} la pantalla principal en {applicationName}";
            var screenIntent = (RagChatIntent?)resolver.Invoke(null, [screenQuestion, null]);
            if (screenIntent is not { RelationCode: "APPLICATION_SCREEN", DirectionCode: "LEFT_TO_RIGHT",
                    SubjectQuery: "principal", ApplicationQuery: not null, SourceEntityType: RagChatEntityType.APPLICATION,
                    OutputEntityType: RagChatEntityType.SCREEN } ||
                !string.Equals(screenIntent.ApplicationQuery, applicationName, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"Registered verb '{verb}' did not resolve a named screen with an explicit application filter.");
        }
    }
    private static void Spec007QueryRegressionPairsStaySafe()
    {
        var pairs = new (string Historical, string Canonical)[]
        {
            ("busca las compañias", "lista las compañías"),
            ("busca las pantallas", "lista las pantallas"),
            ("busca los ususarios", "lista los usuarios"),
            ("busca los roles de HINEBA", "lista los roles de HINEBA"),
            ("dime las pantallas de TURNNO", "lista las pantallas de TURNNO")
        };

        foreach (var pair in pairs)
        {
            var canonical = ResolveCatalogQuestion(pair.Canonical, null)
                ?? throw new Exception("A canonical regression phrase must resolve locally: " + pair.Canonical);
            var historical = ResolveCatalogQuestion(pair.Historical, null);
            if (pair.Historical == "busca los ususarios")
            {
                if (historical is not { NeedsClarification: true, CatalogEntityType: null,
                        ApplicationQuery: null, CompanyQuery: null, SubjectQuery: null })
                    throw new Exception("The historical typo must fail closed without context, not reuse the canonical global user catalog.");
                continue;
            }
            if (historical is not null &&
                (historical.RelationCode != canonical.RelationCode ||
                 historical.DirectionCode != canonical.DirectionCode ||
                 historical.ApplicationQuery != canonical.ApplicationQuery ||
                 historical.CompanyQuery != canonical.CompanyQuery ||
                 historical.SubjectQuery != canonical.SubjectQuery ||
                 historical.OutputEntityType != canonical.OutputEntityType ||
                 historical.CatalogEntityType != canonical.CatalogEntityType))
                throw new Exception("Historical phrase must not resolve to a different relation or filter: " + pair.Historical);
        }

        // The typo remains a literal input for classifier-focused tests; this pure resolver
        // must not rewrite it into a user identifier or perform any data lookup.
        if (ResolveCatalogQuestion("busca los ususarios", null) is { SubjectQuery: not null })
            throw new Exception("The historical user typo must not become a guessed user identifier.");

        var screenAlias = ResolveCatalogQuestion("dime las pantallas de TURNNO", null);
        if (screenAlias is not { Intent: "query", RelationCode: "APPLICATION_SCREEN", ApplicationQuery: "TURNNO",
            CompanyQuery: null, SubjectQuery: null, OutputEntityType: RagChatEntityType.SCREEN, NeedsClarification: false })
            throw new Exception("The added verb must retain the read-only screen query and exact application filter.");
        if (ResolveCatalogQuestion("dime dar de alta una compañía", null) is not null)
            throw new Exception("The screen-list alias must not interpret a registration command as a deterministic read query.");

        var visibleScreens = ResolveCatalogQuestion("dime las pantallas de TURNNO a las que tiene acceso", null);
        if (visibleScreens is not { RelationCode: "USER_VISIBLE_SCREENS", ApplicationQuery: "TURNNO", NeedsClarification: true })
            throw new Exception("The added verb must preserve the missing-user clarification and application filter.");
    }

    private static void RolesFollowupRetainsUser()
    {
        var context = new RagChatContext("ROLE_USER", "RIGHT_TO_LEFT", "Vladimir", null, null, false, DateTime.UtcNow.AddMinutes(2));
        var intent = Resolve("Roles", context);
        if (intent is null || intent.RelationCode != "ROLE_USER" || intent.SubjectQuery != "Vladimir" || intent.DirectionCode != "RIGHT_TO_LEFT")
            throw new Exception("The followup did not preserve its user context and role direction.");
    }

    private static void ScreensFollowupResolvesVisibleScreens()
    {
        var context = new RagChatContext("APPLICATION_USER", "RIGHT_TO_LEFT", "Vladimir", null, "HINEBA", false, DateTime.UtcNow.AddMinutes(2));
        var intent = Resolve("Pantallas", context);
        if (intent is null || intent.RelationCode != "USER_VISIBLE_SCREENS" || intent.SubjectQuery != "Vladimir" || intent.ApplicationQuery != "HINEBA")
            throw new Exception("The followup did not resolve the canonical effective-screen traversal.");
    }

    private static void EntitySelectionUsesContext()
    {
        var context = new RagChatContext("COMPANY_APPLICATION", "LEFT_TO_RIGHT", null, null, null, true, DateTime.UtcNow.AddMinutes(2));
        var intent = Resolve("MarVirtual", context);
        if (intent is null || intent.RelationCode != "COMPANY_APPLICATION" || intent.CompanyQuery != "MarVirtual" || intent.ListEntityOnly)
            throw new Exception("The selected entity was not applied to the stored relation.");
    }

    private static void AllApplicationsListClearsGenericFilter()
    {
        var intent = new RagChatIntent("query", null, null, null)
        {
            RelationCode = "APPLICATION_USER", DirectionCode = "LEFT_TO_RIGHT",
            ApplicationQuery = "todas las aplicaciones activas"
        };
        var method = typeof(RagMarVirtualController).GetMethod("NormalizeEntityListing", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("Entity list normalizer was not found.");
        var normalized = (RagChatIntent?)method.Invoke(null, ["Lista todas las aplicaciones activas", intent])
            ?? throw new Exception("The normalized intent was null.");
        if (!normalized.ListEntityOnly || normalized.ApplicationQuery is not null)
            throw new Exception("A generic application listing filter was not cleared.");
        var explicitFilter = intent with { ApplicationQuery = "HINEBA" };
        var preserved = (RagChatIntent?)method.Invoke(null, ["Lista todas las aplicaciones activas", explicitFilter])
            ?? throw new Exception("The explicit-filter intent was null.");
        if (preserved.ListEntityOnly || preserved.ApplicationQuery != "HINEBA")
            throw new Exception("The normalizer broadened a query with an explicit application filter.");
    }
    private static void NamedUserSearchPreservesFilterAndAsksToResolveHomonyms()
    {
        var intent = new RagChatIntent("query", null, null, null)
        {
            RelationCode = "APPLICATION_USER", DirectionCode = "RIGHT_TO_LEFT", ListEntityOnly = true
        };
        var normalize = typeof(RagMarVirtualController).GetMethod("NormalizeNamedUserLookup", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("Named-user normalizer was not found.");
        var normalized = (RagChatIntent?)normalize.Invoke(null, ["Busca al usuario vladyhm", intent])
            ?? throw new Exception("The normalized user search was null.");
        if (normalized.RelationCode != "APPLICATION_USER" || normalized.DirectionCode != "RIGHT_TO_LEFT"
            || normalized.SubjectQuery != "vladyhm" || normalized.ListEntityOnly || normalized.NeedsClarification)
            throw new Exception($"The named user filter was discarded or broadened to a listing.");

        var rows = new[]
        {
            new RagExplorerRow("Vladimir", "vladyhm", "HINEBA", "HINEBA", "Activa", "Activa", null, null),
            new RagExplorerRow("Test de usuario", "testdeusuario", "HINEBA", "HINEBA", "Activa", "Activa", null, null)
        };
        var homonyms = typeof(RagMarVirtualController).GetMethod("FindHomonyms", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("Homonym resolver was not found.");
        var answer = (string?)homonyms.Invoke(null, [normalized, rows]) ?? string.Empty;
        var expected = "Encontré varias cuentas que coinciden. Indica el nombre de usuario:" + Environment.NewLine
            + "• vladyhm (Vladimir)" + Environment.NewLine
            + "• testdeusuario (Test de usuario)";
        if (answer != expected)
            throw new Exception("The ambiguous user search did not return the expected account choices.");
    }

    private static void T078SingularUserSearchVerbsResolveDirectly()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var resolve = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", flags)
            ?? throw new Exception("Deterministic intent resolver was not found.");
        var named = typeof(RagMarVirtualController).GetMethod("TryResolveNamedUserQuestion", flags)
            ?? throw new Exception("Named-user resolver was not found.");
        var preserve = typeof(RagMarVirtualController).GetMethod("PreservesNamedUserLookupTerm", flags)
            ?? throw new Exception("Named-user retry validator was not found.");

        foreach (var (question, expectedSubject, expectedApplication) in new[]
        {
            ("Busca al usuario de Carlos Delgado", "Carlos Delgado", (string?)null),
            ("Tráeme el usuario de Carlos Delgado", "Carlos Delgado", (string?)null),
            ("Traime el usuario de Carlos Delgado", "Carlos Delgado", (string?)null),
            ("Tráeme usuario de Carlos Delgado", "Carlos Delgado", (string?)null),
            ("Traime el usuario Delgado", "Delgado", (string?)null),
            ("Dame el usuario de Carlos Delgado en REVANNCHA", "Carlos Delgado", "REVANNCHA")
        })
        {
            var intent = (RagChatIntent?)resolve.Invoke(null, [question, null]);
            if (intent is not { RelationCode: "APPLICATION_USER", SubjectQuery: not null, ListEntityOnly: false } ||
                intent.SubjectQuery != expectedSubject || intent.ApplicationQuery != expectedApplication ||
                (expectedApplication is not null && intent.DirectionCode != "LEFT_TO_RIGHT") ||
                (expectedApplication is null && intent.DirectionCode != "RIGHT_TO_LEFT"))
                throw new Exception($"Singular user lookup did not resolve directly or preserve its filter: {question}");
        }

        foreach (var typo in new[] { "Busca el ussuario JUAN", "Busca el ususario JUAN" })
            if (named.Invoke(null, [typo]) is not null || resolve.Invoke(null, [typo, null]) is not null)
                throw new Exception("A misspelled query noun was added as a deterministic alias instead of reaching v5.");

        var plural = (RagChatIntent?)resolve.Invoke(null, ["Tráeme los usuarios de HINEBA", null]);
        if (plural is not { RelationCode: "APPLICATION_USER", DirectionCode: "LEFT_TO_RIGHT", ApplicationQuery: "hineba", SubjectQuery: null, ListEntityOnly: true })
            throw new Exception("The plural application-user listing behavior changed.");
        if (named.Invoke(null, ["Tráeme los usuarios"]) is not null)
            throw new Exception("The no-term plural request must not become a singular named-user search.");

        var valid = (RagChatIntent?)named.Invoke(null, ["Busca el usuario JUAN en REVANNCHA"])
            ?? throw new Exception("The synthetic corrected query did not resolve.");
        if (!(bool)preserve.Invoke(null, ["Busca el ususario JUAN en REVANNCHA", "Busca el usuario JUAN en REVANNCHA", valid])!)
            throw new Exception("A correction of only the query noun did not preserve JUAN and REVANNCHA.");
        var changedTerm = valid with { SubjectQuery = "JOHN" };
        if ((bool)preserve.Invoke(null, ["Busca el ususario JUAN en REVANNCHA", "Busca el usuario JUAN en REVANNCHA", changedTerm])!)
            throw new Exception("The retry validator allowed a changed search term.");
        if ((bool)preserve.Invoke(null, ["Busca el ususario JUAN en REVANNCHA", "Busca el usuario JUAN", valid])!)
            throw new Exception("The retry validator allowed a dropped application filter.");

        var safeMessage = typeof(RagMarVirtualController).GetMethod("SafeAgentMessage", flags)
            ?? throw new Exception("Safe agent message validator was not found.");
        var placeholder = "Consulta interpretada para validación en el catálogo.";
        var safe = (string)safeMessage.Invoke(null, [placeholder, "Busca el ususario JUAN en REVANNCHA"])!;
        if (safe.Contains("Consulta interpretada", StringComparison.OrdinalIgnoreCase) ||
            safe.Contains("¿Qué usuario quieres buscar?", StringComparison.Ordinal) ||
            !safe.Contains("no realicé la búsqueda", StringComparison.OrdinalIgnoreCase))
            throw new Exception("The catalog-validation placeholder was allowed as a final answer or repeated a term already supplied.");

        var rows = new[]
        {
            new RagExplorerRow("REVANNCHA", "REVANNCHA", "Carlos Delgado QA", "SPEC006CHAT68QA_CARLOS", "Activa", "Activa", null, null, null, "user-carlos"),
            new RagExplorerRow("REVANNCHA", "REVANNCHA", "Carlos Delgado QA", "SPEC006CHAT68QA_CARLOS_ALIAS", "Activa", "Activa", null, null, null, "user-carlos")
        };
        var homonyms = typeof(RagMarVirtualController).GetMethod("FindHomonyms", flags)
            ?? throw new Exception("Homonym resolver was not found.");
        if (homonyms.Invoke(null, [valid with { SubjectQuery = "Carlos Delgado" }, rows]) is not null)
            throw new Exception("Rows for the same stable user identity were not deduplicated.");
        var distinct = rows.Append(new RagExplorerRow("REVANNCHA", "REVANNCHA", "Carlos Delgado QA", "SPEC006CHAT68QA_CARLOS_2", "Activa", "Activa", null, null, null, "user-carlos-2")).ToArray();
        if (homonyms.Invoke(null, [valid with { SubjectQuery = "Carlos Delgado" }, distinct]) is not string ambiguity ||
            !ambiguity.Contains("Encontré varias cuentas", StringComparison.Ordinal))
            throw new Exception("Distinct matching synthetic users must ask for disambiguation.");

        var preferExact = typeof(RagMarVirtualController).GetMethod("PreferExactUserName", flags)
            ?? throw new Exception("Exact user match prioritizer was not found.");
        var nameOnly = new RagExplorerRow("REVANNCHA", "REVANNCHA", "Carlos Delgado", "SPEC006CHAT68QA_NAMEMATCH", "Activa", "Activa", null, null, null, "user-name-only");
        var usernameOnly = new RagExplorerRow("REVANNCHA", "REVANNCHA", "Persona sintética", "SPEC006CHAT68QA_USERNAME", "Activa", "Activa", null, null, null, "user-username-only");
        var nameMatched = (IReadOnlyList<RagExplorerRow>)preferExact.Invoke(null,
            [valid with { SubjectQuery = "Carlos Delgado" }, new[] { nameOnly, usernameOnly }])!;
        if (nameMatched.Count != 1 || nameMatched[0].RightIdentity != "user-name-only")
            throw new Exception("Exact display-name matches must be preferred in the synthetic catalog results.");
        var usernameMatched = (IReadOnlyList<RagExplorerRow>)preferExact.Invoke(null,
            [valid with { SubjectQuery = "SPEC006CHAT68QA_USERNAME" }, new[] { nameOnly, usernameOnly }])!;
        if (usernameMatched.Count != 1 || usernameMatched[0].RightIdentity != "user-username-only")
            throw new Exception("Exact username matches must be preferred in the synthetic catalog results.");
    }

    private static void T078AgentRetryIsSingleAndPreservesFailure()
    {
        var retry = typeof(RagMarVirtualController).GetMethod("ExecuteSingleAcceptedCatalogRetryAsync", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("Single catalog retry helper was not found.");
        var calls = 0;
        var synthetic = new[]
        {
            new RagExplorerRow("Juan QA", "SPEC006CHAT68QA_JUAN", "REVANNCHA", "REVANNCHA", "Activa", "Activa", null, null)
        };
        var resultTask = (Task<IReadOnlyList<RagExplorerRow>>)retry.Invoke(null, [new Func<Task<IReadOnlyList<RagExplorerRow>>>(() =>
        {
            calls++;
            return Task.FromResult<IReadOnlyList<RagExplorerRow>>(synthetic);
        })])!;
        var result = resultTask.GetAwaiter().GetResult();
        if (calls != 1 || result.Count != 1 || result[0].LeftCode != "SPEC006CHAT68QA_JUAN")
            throw new Exception("Accepted retry did not perform exactly one synthetic catalog lookup.");

        calls = 0;
        var noMatchTask = (Task<IReadOnlyList<RagExplorerRow>>)retry.Invoke(null, [new Func<Task<IReadOnlyList<RagExplorerRow>>>(() =>
        {
            calls++;
            return Task.FromResult<IReadOnlyList<RagExplorerRow>>(Array.Empty<RagExplorerRow>());
        })])!;
        if (noMatchTask.GetAwaiter().GetResult().Count != 0 || calls != 1)
            throw new Exception("A successful empty catalog result was not distinguished from a retry.");

        calls = 0;
        var technical = new InvalidOperationException("synthetic catalog failure");
        var errorTask = (Task<IReadOnlyList<RagExplorerRow>>)retry.Invoke(null, [new Func<Task<IReadOnlyList<RagExplorerRow>>>(() =>
        {
            calls++;
            return Task.FromException<IReadOnlyList<RagExplorerRow>>(technical);
        })])!;
        try
        {
            errorTask.GetAwaiter().GetResult();
            throw new Exception("Technical catalog failure was converted to no-match.");
        }
        catch (InvalidOperationException error) when (ReferenceEquals(error, technical))
        {
            if (calls != 1) throw new Exception("Technical failure caused another catalog invocation.");
        }
    }

    private static void UserContactQuestionsResolveDeterministically()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var resolve = typeof(RagMarVirtualController).GetMethod("TryResolveUserContactQuestion", flags)
            ?? throw new Exception("User-contact resolver was not found.");
        foreach (var (question, relation, subject) in new[]
        {
            ("Dame el telefono de vladyhm@gmail.com", "USER_PHONE", "vladyhm@gmail.com"),
            ("Dame el email de vladyhm@gmail.com", "USER_EMAIL", "vladyhm@gmail.com"),
            ("Dame el teléfono de Vladimir QA", "USER_PHONE", "vladimir qa"),
            ("Dame el correo electrónico del usuario vladyhm", "USER_EMAIL", "vladyhm")
        })
        {
            var intent = (RagChatIntent?)resolve.Invoke(null, [question]);
            if (intent is not { Intent: "query", DirectionCode: "LEFT_TO_RIGHT" } ||
                intent.RelationCode != relation || intent.SubjectQuery != subject)
                throw new Exception($"Contact question was not deterministically resolved: {question}");
        }

        if (resolve.Invoke(null, ["Dame el teléfono de los usuarios"]) is not null)
            throw new Exception("Bulk contact lookup must not be accepted by the specific-user resolver.");
    }

    private static void UserContactPresentationIsAccountSpecific()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var project = typeof(RagMarVirtualController).GetMethod("ProjectAnswer", flags)
            ?? throw new Exception("Answer projector was not found.");
        foreach (var (relation, detail, expected) in new[]
        {
            ("USER_EMAIL", "vladyhm@example.test", "Correo electrónico: vladyhm@example.test"),
            ("USER_PHONE", "+52 555 010 2020", "Teléfono: +52 555 010 2020"),
            ("USER_PHONE", (string?)null, "Teléfono no registrado.")
        })
        {
            var intent = new RagChatIntent("query", null, "vladyhm@example.test", null)
            {
                RelationCode = relation,
                DirectionCode = "LEFT_TO_RIGHT"
            };
            var response = (RagChatPresentation)project.Invoke(null,
                [intent, new[] { new RagExplorerRow("Vladimir", "vladyhm", "Correo electrónico", relation, "Activa", null, detail, null, "user-guid", null) }])!;
            if (response.Groups is not { Count: 1 } groups || groups[0].Heading != "vladyhm (Vladimir)" ||
                groups[0].CommonAttributes != expected || groups[0].Items.Count != 0)
                throw new Exception("Contact details must be presented under the distinguishable account and only when requested.");
        }

        var homonyms = new[]
        {
            new RagExplorerRow("Cuenta uno", "user.one", "Teléfono", "Phone", "Activa", null, "+52 555 010 1111", null, "user-1"),
            new RagExplorerRow("Cuenta dos", "user.two", "Teléfono", "Phone", "Activa", null, "+52 555 010 2222", null, "user-2")
        };
        var grouped = (RagChatPresentation)project.Invoke(null,
            [new RagChatIntent("query", null, "usuario", null) { RelationCode = "USER_PHONE", DirectionCode = "LEFT_TO_RIGHT" }, homonyms])!;
        if (grouped.Groups is not { Count: 2 } choices || choices.Select(group => group.Heading).Distinct().Count() != 2)
            throw new Exception("Homonymous account contacts must remain distinguishable by username.");
    }

    private static void RoleUserResultsUseEmailOnlyReferences()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var project = typeof(RagMarVirtualController).GetMethod("ProjectAnswerWithUserEmailMap", flags)
            ?? throw new Exception("Email-aware answer projector was not found.");
        const string email = "qa.chat68.vlady@example.test";
        const string userName = "SPEC006CHAT68QA_VLADY";
        const string userNameLabel = "Vlady QA SPEC006CHAT68QA";
        var intent = new RagChatIntent("query", null, "SPEC006CHAT68QA_ADMIN", null)
        {
            RelationCode = "ROLE_USER",
            DirectionCode = "LEFT_TO_RIGHT",
            ApplicationQuery = "SPEC006CHAT68QA App A"
        };
        var rows = new[]
        {
            new RagExplorerRow("Admin", "SPEC006CHAT68QA_ADMIN", userNameLabel, userName,
                "Definido", "Activa", null, null, "role-guid", "user-guid", "SPEC006CHAT68QA App A")
        };
        var emails = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [userName] = email };
        var presentation = (RagChatPresentation)project.Invoke(null, [intent, rows, emails])!;
        var fragments = presentation.SelectableContent?.Groups?.SelectMany(group => group.Items)
            .SelectMany(item => item).Where(fragment => fragment.Entity is not null).ToArray() ?? [];
        var reference = fragments.Select(fragment => fragment.Entity!).SingleOrDefault();
        if (presentation.Kind != "results" || presentation.Groups is not { Count: 1 } groups ||
            !groups[0].Heading.Contains("Admin", StringComparison.Ordinal) ||
            !groups[0].Heading.Contains("SPEC006CHAT68QA App A", StringComparison.Ordinal) ||
            groups[0].Items is not { Count: 1 } items || items[0] != $"{userName} ({userNameLabel})" ||
            fragments.Length != 1 || reference is not { EntityType: RagChatEntityType.USER } ||
            reference.EntityId == Guid.Empty || reference.DisplayLabel != email || reference.InsertionText != email ||
            presentation.SelectableContent?.Groups is not { Count: 1 } selectableGroups ||
            !selectableGroups[0].Items.SelectMany(item => item).Any(fragment => fragment.Text == $"{userName} ({userNameLabel})" && fragment.Entity?.EntityType == RagChatEntityType.USER) ||
            groups[0].Items.Any(item => item.Contains(email, StringComparison.Ordinal)))
            throw new Exception("ROLE_USER projection must preserve the original answer and expose only the canonical email in a selectable USER reference.");

        var noEmailPresentation = (RagChatPresentation)project.Invoke(null, [intent, rows,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)])!;
        var noEmailFragments = noEmailPresentation.SelectableContent?.Groups?.SelectMany(group => group.Items)
            .SelectMany(item => item).ToArray() ?? [];
        if (noEmailPresentation.Groups?[0].Items.SingleOrDefault() != $"{userName} ({userNameLabel})" ||
            noEmailFragments.Any(fragment => fragment.Entity?.EntityType == RagChatEntityType.USER))
            throw new Exception("ROLE_USER must preserve the original answer and omit a selectable USER identity when email is unavailable.");
    }

    private static void RoleUserRightToLeftGroupHeaderUsesEmailOnlyReference()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var project = typeof(RagMarVirtualController).GetMethod("ProjectAnswerWithUserEmailMap", flags)
            ?? throw new Exception("Email-aware answer projector was not found.");
        const string email = "qa.chat68.carlos@example.test";
        const string userName = "SPEC006CHAT68QA_CARLOS";
        const string userDisplayName = "Carlos QA SPEC006CHAT68QA";
        var intent = new RagChatIntent("query", null, email, null)
        {
            RelationCode = "ROLE_USER",
            DirectionCode = "RIGHT_TO_LEFT",
            ApplicationQuery = "REVANNCHA"
        };
        var rows = new[]
        {
            new RagExplorerRow(userDisplayName, userName, "Administrador", "SPEC006CHAT68QA_ADMIN",
                "Activa", "Definido", null, null, "user-guid", "role-guid", "REVANNCHA")
        };
        var withoutEmail = (RagChatPresentation)project.Invoke(null, [intent, rows,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)])!;
        var withEmail = (RagChatPresentation)project.Invoke(null, [intent, rows,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [userName] = email }])!;

        var selectableGroup = withEmail.SelectableContent?.Groups?.SingleOrDefault()
            ?? throw new Exception("ROLE_USER right-to-left projection must retain its grouped selectable header.");
        var header = selectableGroup.Heading.Single();
        var reference = header.Entity;
        if (withEmail.Kind != withoutEmail.Kind || withEmail.Heading != withoutEmail.Heading ||
            withEmail.Groups?.Single().Heading != withoutEmail.Groups?.Single().Heading ||
            !withEmail.Groups!.Single().Items.SequenceEqual(withoutEmail.Groups!.Single().Items) ||
            header.Text != withoutEmail.SelectableContent?.Groups?.Single().Heading.Single().Text ||
            reference is not { EntityType: RagChatEntityType.USER } || reference.EntityId == Guid.Empty ||
            reference.DisplayLabel != email || reference.InsertionText != email)
            throw new Exception("ROLE_USER right-to-left group selection must retain visible response text and use the email for the USER reference without changing its structured identity.");

        var missingEmailGroup = withoutEmail.SelectableContent?.Groups?.Single()
            ?? throw new Exception("Missing-email response must retain the visible group.");
        var missingEmailFragments = missingEmailGroup.Heading.Concat(missingEmailGroup.Items.SelectMany(item => item)).ToArray();
        if (missingEmailGroup.Heading.Single().Entity?.EntityType == RagChatEntityType.USER ||
            missingEmailFragments.Any(fragment => fragment.Entity is { EntityType: RagChatEntityType.USER }) ||
            missingEmailGroup.Heading.Single().Text != selectableGroup.Heading.Single().Text)
            throw new Exception("When the email is unavailable, ROLE_USER must not fall back to a selectable username/name or change the visible answer.");
    }

    private static void ApplicationUserResultsUseEmailOnlyReferences()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var project = typeof(RagMarVirtualController).GetMethod("ProjectAnswerWithUserEmailMap", flags)
            ?? throw new Exception("Email-aware answer projector was not found.");
        const string email = "qa.chat68.carlos@example.test";
        const string userName = "SPEC006CHAT68QA_CARLOS";
        const string userDisplayName = "Carlos QA SPEC006CHAT68QA";
        var intent = new RagChatIntent("query", null, "SPEC006CHAT68QA_APP_A", null)
        {
            RelationCode = "APPLICATION_USER",
            DirectionCode = "LEFT_TO_RIGHT",
            ApplicationQuery = "SPEC006CHAT68QA App A"
        };
        var rows = new[]
        {
            new RagExplorerRow("SPEC006CHAT68QA App A", "SPEC006CHAT68QA_APP_A", userDisplayName, userName,
                "Activa", "Activa", null, null, "app-guid", "user-guid")
        };
        var emails = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [userName] = email };
        var presentation = (RagChatPresentation)project.Invoke(null, [intent, rows, emails])!;
        var fragments = presentation.SelectableContent?.Groups?.SelectMany(group => group.Items)
            .SelectMany(item => item).Where(fragment => fragment.Entity is not null).ToArray() ?? [];
        var reference = fragments.Select(fragment => fragment.Entity!)
            .SingleOrDefault(entity => entity.EntityType == RagChatEntityType.USER);
        if (presentation.Kind != "results" || presentation.Groups is not { Count: 1 } groups ||
            groups[0].Items is not { Count: 1 } items || items[0] != $"{userName} ({userDisplayName})" ||
            fragments.Length != 1 || fragments[0].Text != $"{userName} ({userDisplayName})" || reference is not { EntityType: RagChatEntityType.USER } ||
            reference.EntityId == Guid.Empty || reference.DisplayLabel != email || reference.InsertionText != email ||
            groups[0].Items.Any(item => item.Contains(email, StringComparison.Ordinal)))
            throw new Exception("APPLICATION_USER must preserve the original answer and keep the selectable USER reference email-only.");

        var noEmail = (RagChatPresentation)project.Invoke(null, [intent, rows,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)])!;
        var noEmailFragments = noEmail.SelectableContent?.Groups?.SelectMany(group => group.Items)
            .SelectMany(item => item).ToArray() ?? [];
        if (noEmail.Groups?[0].Items.SingleOrDefault() != $"{userName} ({userDisplayName})" ||
            noEmailFragments.Any(fragment => fragment.Entity?.EntityType == RagChatEntityType.USER) ||
            noEmail.Groups[0].Items.Any(item => item.Contains(email, StringComparison.Ordinal)))
            throw new Exception("APPLICATION_USER must preserve the original answer but not create a selectable USER identity without email.");
    }
    private static void NamedUserLookupIgnoresConnector()
    {
        var controller = typeof(RagMarVirtualController);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var normalize = controller.GetMethod("NormalizeNamedUserLookup", flags)!;
        var homonyms = controller.GetMethod("FindHomonyms", flags)!;
        var modelIntent = new RagChatIntent("query", null, null, null) { ListEntityOnly = true };
        var lookup = (RagChatIntent)normalize.Invoke(null, ["busca al usuario de Carlos Delgado", modelIntent])!;
        if (lookup is not { SubjectQuery: "Carlos Delgado", RelationCode: "APPLICATION_USER", DirectionCode: "RIGHT_TO_LEFT", ListEntityOnly: false })
            throw new Exception("Expected the subject without the connector.");

        var compound = (RagChatIntent)normalize.Invoke(null, ["Busca al usuario de Ana de la Cruz", modelIntent])!;
        if (compound.SubjectQuery != "Ana de la Cruz")
            throw new Exception("The lookup removed a preposition inside the name.");

        var rows = new[]
        {
            new RagExplorerRow("Juan Carlos Delgado", "qa-a@example.test", "Faro", "ELFARO", "Activa", "Activa", null, null),
            new RagExplorerRow("Carlos Delgado", "qa-b@example.test", "Faro", "ELFARO", "Activa", "Activa", null, null)
        };
        var reply = (string?)homonyms.Invoke(null, [lookup, rows]);
        if (reply is null || !reply.StartsWith("Encontré varias cuentas que coinciden.") ||
            rows.Any(row => !reply.Contains(row.LeftCode!)))
            throw new Exception("Expected a clarification listing both distinct accounts.");
    }

    private static void RoleLookupParsesEmailAndApplication()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var normalize = typeof(RagMarVirtualController).GetMethod("NormalizeRoleUserLookup", flags)
            ?? throw new Exception("Role lookup normalizer was not found.");
        var classified = new RagChatIntent("query", null, null, null)
        {
            RelationCode = "ROLE_USER", DirectionCode = "LEFT_TO_RIGHT"
        };
        var normalized = (RagChatIntent)normalize.Invoke(null,
            ["Del usuario vladyhm@gmail.com que roles tiene en la aplicacion EL FARO", classified])!;
        if (normalized is not { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT",
            SubjectQuery: "vladyhm@gmail.com", ApplicationQuery: "ELFARO", ListEntityOnly: false, NeedsClarification: false })
            throw new Exception("The role lookup must preserve the email and resolve EL FARO to its catalog code.");

        var nameQuery = (RagChatIntent)normalize.Invoke(null,
            ["¿Qué roles tiene el usuario Ana en la aplicación El Faro?", classified])!;
        if (nameQuery.SubjectQuery != "ana" || nameQuery.ApplicationQuery != "ELFARO")
            throw new Exception("The alternate role question form was not normalized.");

        foreach (var (question, expectedApplication) in new[]
        {
            ("que roles tiene vladyhm@gmail.com en REVANNCHA", "REVANNCHA"),
            ("que roles tiene vladyhm@gmail.com en la aplicacion REVANNCHA", "REVANNCHA")
        })
        {
            var scoped = (RagChatIntent)normalize.Invoke(null, [question, classified])!;
            if (scoped.RelationCode != "ROLE_USER" || scoped.DirectionCode != "RIGHT_TO_LEFT" ||
                scoped.SubjectQuery != "vladyhm@gmail.com" || scoped.ApplicationQuery != expectedApplication)
                throw new Exception("A role lookup must keep the exact user and requested application scope.");
        }
    }

    private static void RoleQueriesResolveDeterministically()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var controller = typeof(RagMarVirtualController);
        var companyResolver = controller.GetMethod("TryResolveCompanyApplicationsQuestion", flags)!;
        var company = (RagChatIntent?)companyResolver.Invoke(null, ["Dame las aplicaciones de HINEBA"]);
        if (company is not { RelationCode: "COMPANY_APPLICATION", DirectionCode: "LEFT_TO_RIGHT", CompanyQuery: "hineba", ApplicationQuery: null })
            throw new Exception("Company application lookup did not keep HINEBA in the company filter.");

        var transportes = (RagChatIntent?)companyResolver.Invoke(null, ["Busca las aplicaciones de Transportes El Minero"]);
        if (transportes is not { RelationCode: "COMPANY_APPLICATION", DirectionCode: "LEFT_TO_RIGHT",
            CompanyQuery: "transportes el minero", ApplicationQuery: null })
            throw new Exception("Explicit company application lookup must retain the requested company filter.");

        var catalogResolver = controller.GetMethod("TryResolveRoleCatalogQuestion", flags)!;
        var catalog = (RagChatIntent?)catalogResolver.Invoke(null, ["Dime los roles disponibles para HINEBA"]);
        var turnno = (RagChatIntent?)catalogResolver.Invoke(null, ["Los roles de la aplicación TURNNO"]);
        if (turnno is not { RelationCode: "ROLE_DESCRIPTION", DirectionCode: "LEFT_TO_RIGHT", SubjectQuery: null, ApplicationQuery: "turnno" })
            throw new Exception("Application roles for TURNNO must resolve to the existing role catalog and preserve its application filter.");
        if (catalog is not { RelationCode: "ROLE_DESCRIPTION", DirectionCode: "LEFT_TO_RIGHT", SubjectQuery: null, ApplicationQuery: "hineba" })
            throw new Exception("Role catalog lookup did not keep HINEBA in the application filter.");

        var screenResolver = controller.GetMethod("TryResolveScreenRolesQuestion", flags)!;
        var screenOnly = (RagChatIntent?)screenResolver.Invoke(null, ["Los roles de ConsultaCatalogo"]);
        if (screenOnly is not { RelationCode: "SCREEN_ROLE", DirectionCode: "LEFT_TO_RIGHT", SubjectQuery: "ConsultaCatalogo", ApplicationQuery: null })
            throw new Exception("Screen role lookup did not resolve to reverse SCREEN_ROLE.");

        var screenAndApp = (RagChatIntent?)screenResolver.Invoke(null, ["¿Qué roles dan acceso a ConsultaCatalogo en HINEBA?"]);
        if (screenAndApp is not { RelationCode: "SCREEN_ROLE", DirectionCode: "LEFT_TO_RIGHT", SubjectQuery: "ConsultaCatalogo", ApplicationQuery: "HINEBA" })
            throw new Exception("Screen role lookup did not preserve both screen and application filters.");
        if (screenResolver.Invoke(null, ["Dime los roles disponibles para HINEBA"]) is not null)
            throw new Exception("An application role catalog lookup must not be mistaken for a screen lookup.");
    }

    private static void FullChat68PhrasesResolveDeterministically()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var resolver = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", flags)
            ?? throw new Exception("Full deterministic chat resolver was not found.");
        RagChatIntent? Resolve(string question) => (RagChatIntent?)resolver.Invoke(null, [question, null]);

        var catalog = Resolve("Los roles de la aplicación TURNNO.");
        if (catalog is not { RelationCode: "ROLE_DESCRIPTION", DirectionCode: "LEFT_TO_RIGHT", ApplicationQuery: "turnno" })
            throw new Exception("Application role catalog query was captured as a user-role lookup.");
        var screen = Resolve("Los roles de SPEC006CHAT68QA_SCREEN.");
        if (screen is not { RelationCode: "SCREEN_ROLE", DirectionCode: "LEFT_TO_RIGHT", SubjectQuery: "SPEC006CHAT68QA_SCREEN" })
            throw new Exception("Generic roles-for-screen query was captured by another resolver.");
        var screenPrefixed = Resolve("¿Qué roles tiene la pantalla SPEC006CHAT68QA_SCREEN?");
        if (screenPrefixed is not { RelationCode: "SCREEN_ROLE", DirectionCode: "LEFT_TO_RIGHT", SubjectQuery: "SPEC006CHAT68QA_SCREEN" })
            throw new Exception("Roles for an explicit screen did not resolve to SCREEN_ROLE.");
        var screenRoles = Resolve("Dame roles de la pantalla SPEC006CHAT68QA_SCREEN en la aplicación HINEBA");
        if (screenRoles is not { RelationCode: "SCREEN_ROLE", DirectionCode: "LEFT_TO_RIGHT", SourceEntityType: RagChatEntityType.SCREEN, SubjectQuery: "SPEC006CHAT68QA_SCREEN", ApplicationQuery: "HINEBA" })
            throw new Exception("The broad role-catalog resolver captured a screen-role relation.");
        var user = Resolve("Del usuario qa.chat68.vlady@example.test, ¿qué roles tiene en la aplicación EL FARO?");
        if (user is not { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "qa.chat68.vlady@example.test", ApplicationQuery: "ELFARO" })
            throw new Exception("The del-usuario phrasing failed to preserve the exact account and application.");
        var roleScreens = Resolve("¿A qué pantallas tiene acceso el rol SPEC006CHAT68QA_ADMIN · Descripción: SPEC006CHAT68QA synthetic admin TURNNO?");
        if (roleScreens is not { RelationCode: "SCREEN_ROLE", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "SPEC006CHAT68QA_ADMIN", ApplicationQuery: "TURNNO" })
            throw new Exception($"Role-to-screen lookup failed to retain the role and application from its displayed label: {roleScreens?.RelationCode}/{roleScreens?.DirectionCode}/{roleScreens?.SubjectQuery}/{roleScreens?.ApplicationQuery}.");
        var compositeRoleWithAccess = Resolve("¿A qué pantallas tiene acceso con el rol FARO_ADMIN-ELFARO?");
        if (compositeRoleWithAccess is not { RelationCode: "SCREEN_ROLE", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "FARO_ADMIN", ApplicationQuery: "ELFARO" })
            throw new Exception("Role-to-screen lookup failed to parse the 'con el rol FARO_ADMIN-ELFARO' phrasing.");
        var compositeRoleBeforeQuestion = Resolve("El rol FARO_ADMIN-ELFARO a qué pantallas tiene acceso?");
        if (compositeRoleBeforeQuestion is not { RelationCode: "SCREEN_ROLE", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "FARO_ADMIN", ApplicationQuery: "ELFARO" })
            throw new Exception("Role-to-screen lookup failed when the composite role precedes the question.");
        var syntheticCompositeRoleWithAccess = Resolve("¿A qué pantallas tiene acceso con el rol SPEC006CHAT68QA_ADMIN-ELFARO?");
        if (syntheticCompositeRoleWithAccess is not { RelationCode: "SCREEN_ROLE", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "SPEC006CHAT68QA_ADMIN", ApplicationQuery: "ELFARO" })
            throw new Exception("The DEV synthetic composite role did not retain its ELFARO scope.");
        var userAccess = Resolve("¿Qué accesos tiene el usuario QA_USER_T077 en HINEBA?");
        if (userAccess is not { RelationCode: "APPLICATION_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "qa_user_t077", ApplicationQuery: "HINEBA", NeedsClarification: true, ClarificationText: not null })
            throw new Exception("Ambiguous user-access lookup must ask for the access type and keep the explicit HINEBA filter.");
        if (Resolve("¿Por qué Vlady QA SPEC006CHAT68QA no ve Inventario?") is not { Intent: "out_of_scope" })
            throw new Exception("Visibility diagnosis must not invent a cause from access data.");
        var appContext = new RagChatContext("APPLICATION_USER", "RIGHT_TO_LEFT", null, null, "SPEC006CHAT68QA_APP_A", true, DateTime.UtcNow.AddMinutes(2));
        var currentAppUsers = (RagChatIntent?)resolver.Invoke(null, ["¿Qué usuarios están habilitados en esta aplicación?", appContext]);
        if (currentAppUsers is not { RelationCode: "APPLICATION_USER", DirectionCode: "LEFT_TO_RIGHT", ApplicationQuery: "SPEC006CHAT68QA_APP_A", ListEntityOnly: true })
            throw new Exception("Current-application follow-up dropped its application scope.");
        var userContext = new RagChatContext("APPLICATION_USER", "RIGHT_TO_LEFT", "qa.chat68.vlady@example.test", null, null, false, DateTime.UtcNow.AddMinutes(2));
        var currentUserApps = (RagChatIntent?)resolver.Invoke(null, ["¿En qué aplicaciones está habilitado este usuario?", userContext]);
        if (currentUserApps is not { RelationCode: "APPLICATION_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "qa.chat68.vlady@example.test", ApplicationQuery: null, ListEntityOnly: true })
            throw new Exception("Current-user application follow-up dropped its user scope.");
        var deviceContext = new RagChatContext("USER_DEVICE", "RIGHT_TO_LEFT", "qa.chat68.vlady@example.test", null, null, false, DateTime.UtcNow.AddMinutes(2));
        var currentUserDevices = (RagChatIntent?)resolver.Invoke(null, ["¿Qué dispositivos tiene registrados este usuario?", deviceContext]);
        if (currentUserDevices is not { RelationCode: "USER_DEVICE", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "qa.chat68.vlady@example.test", ListEntityOnly: true })
            throw new Exception("Current-user device follow-up dropped its user scope.");
        var companyContext = new RagChatContext("COMPANY_APPLICATION", "LEFT_TO_RIGHT", null, null, null, true, DateTime.UtcNow.AddMinutes(2));
        var selectedCompany = (RagChatIntent?)resolver.Invoke(null, ["HINEBA", companyContext]);
        if (selectedCompany is not { RelationCode: "COMPANY_APPLICATION", DirectionCode: "LEFT_TO_RIGHT", CompanyQuery: "HINEBA" })
            throw new Exception("Company selection did not refine the preceding company catalog.");
        var deviceOwner = Resolve("¿A qué usuario corresponde el dispositivo SPEC006CHAT68QA_DEVICE01?");
        if (deviceOwner is not { RelationCode: "NONE", NeedsClarification: true, LocalMessage: not null })
            throw new Exception("Device-owner lookup must remain unsupported without an approved device identifier.");
        var byEmail = Resolve("Dime los roles de qa.chat68.vlady@example.test.");
        if (byEmail is not { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "qa.chat68.vlady@example.test" })
            throw new Exception("Roles-by-email regression: email query was mistaken for a screen query.");
    }

    private static void T077Case66Clarifies()
    {
        var unscoped = ResolveDeterministic("¿Qué accesos tiene QA_USER_T077?");
        if (unscoped is not
            {
                RelationCode: "APPLICATION_USER", DirectionCode: "RIGHT_TO_LEFT",
                SubjectQuery: "qa_user_t077", ApplicationQuery: null,
                NeedsClarification: true, ClarificationText: not null
            })
            throw new Exception($"Case66 must return a concrete clarification intent before any catalog relation is queried; got {unscoped?.RelationCode}/{unscoped?.DirectionCode}/{unscoped?.SubjectQuery}/{unscoped?.ApplicationQuery}/clarify={unscoped?.NeedsClarification}.");
        if (!Clarify(unscoped).Contains("aplicaciones habilitadas", StringComparison.OrdinalIgnoreCase) ||
            !Clarify(unscoped).Contains("roles asignados", StringComparison.OrdinalIgnoreCase) ||
            !Clarify(unscoped).Contains("pantallas visibles", StringComparison.OrdinalIgnoreCase))
            throw new Exception("Case66 clarification must offer concrete access categories.");

        // The regression invokes only the pure intent resolver and clarification formatter:
        // no repository, SQL connection, Foundry client, or real account data is created.
    }

    private static void T077Case67ClarifiesAndRetainsFilter()
    {
        var scoped = ResolveDeterministic("¿Qué accesos tiene el usuario QA_USER_T077 en HINEBA?");
        if (scoped is not
            {
                RelationCode: "APPLICATION_USER", DirectionCode: "RIGHT_TO_LEFT",
                SubjectQuery: "qa_user_t077", ApplicationQuery: "HINEBA",
                NeedsClarification: true, ClarificationText: not null
            })
            throw new Exception("Case67 must clarify while retaining the explicit HINEBA application filter.");
        if (!Clarify(scoped).Contains("en HINEBA", StringComparison.Ordinal))
            throw new Exception("Case67 clarification must explicitly retain HINEBA.");
        // Pure resolver/formatter test: no repository, SQL connection, Foundry client, or real account data.
    }

    private static void T077ExplicitMembershipRemainsAvailable()
    {
        var membership = ResolveDeterministic("¿Qué usuarios están habilitados en HINEBA?");
        if (membership is not
            {
                RelationCode: "APPLICATION_USER", DirectionCode: "LEFT_TO_RIGHT",
                ApplicationQuery: not null, NeedsClarification: false
            } || !string.Equals(membership.ApplicationQuery, "HINEBA", StringComparison.OrdinalIgnoreCase))
            throw new Exception($"Explicit membership lookup must remain APPLICATION_USER/LEFT_TO_RIGHT with HINEBA and no clarification; got {membership?.RelationCode}/{membership?.DirectionCode}/{membership?.ApplicationQuery}/clarify={membership?.NeedsClarification}.");
        // Resolver regression: no repository, SQL connection, or Foundry client is created.
    }

    private static void T077Case68RemainsOutOfScope()
    {
        var visibilityDiagnosis = ResolveDeterministic("¿Por qué QA_USER_T077 no ve Inventario?");
        if (visibilityDiagnosis is not { Intent: "out_of_scope" })
            throw new Exception("Case68 visibility diagnosis must remain out_of_scope.");
        // Guard regression: no repository, SQL connection, or Foundry client is created.
    }

    private static RagChatIntent? ResolveDeterministic(string question)
    {
        var resolver = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("Deterministic resolver was not found.");
        return (RagChatIntent?)resolver.Invoke(null, [question, null]);
    }

    private static string Clarify(RagChatIntent intent) =>
        (string)typeof(RagMarVirtualController)
            .GetMethod("Clarification", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [intent])!;

    private static void Chat68FailedQueriesResolveDeterministically()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var resolver = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", flags)
            ?? throw new Exception("Full deterministic chat resolver was not found.");
        RagChatIntent? Resolve(string query) => (RagChatIntent?)resolver.Invoke(null, [query, null]);

        Check(Resolve("Los roles de ConsultaCatalogo."), "SCREEN_ROLE", "LEFT_TO_RIGHT", "ConsultaCatalogo", null);
        Check(Resolve("¿Qué roles dan acceso a ConsultaCatálogo en HINEBA?"), "SCREEN_ROLE", "LEFT_TO_RIGHT", "ConsultaCatalogo", "HINEBA");
        var appScreens = Resolve("¿Qué pantallas tiene HINEBA?");
        if (appScreens is not { RelationCode: "APPLICATION_SCREEN", DirectionCode: "LEFT_TO_RIGHT", ApplicationQuery: "HINEBA", ListEntityOnly: false })
            throw new Exception("HINEBA screen listing must resolve directly with its application filter.");
        var owningApplication = Resolve("¿A qué aplicación pertenece la pantalla SPEC006CHAT68QA Screen SPEC006CHAT68QA_APP_A?");
        if (owningApplication is not { RelationCode: "APPLICATION_SCREEN", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "spec006chat68qa screen spec006chat68qa_app_a", OutputEntityType: RagChatEntityType.APPLICATION })
            throw new Exception("A selected screen must resolve the application that owns it.");
        var grantedScreens = Resolve("¿Qué pantallas concede SPEC006CHAT68QA_ADMIN-SPEC006CHAT68QA_APP_A en la aplicación SPEC006CHAT68QA App A?");
        if (grantedScreens is not { RelationCode: "SCREEN_ROLE", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "spec006chat68qa_admin", ApplicationQuery: "spec006chat68qa app a" })
            throw new Exception($"A selected role and application must remain paired: {grantedScreens?.RelationCode}/{grantedScreens?.DirectionCode}/{grantedScreens?.SubjectQuery}/{grantedScreens?.ApplicationQuery}.");
        var turnnoRole = Resolve("¿A qué pantallas tiene acceso el rol ADMIN · Descripción: Administrador TURNNO?");
        if (turnnoRole is not { RelationCode: "SCREEN_ROLE", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "ADMIN", ApplicationQuery: "TURNNO" })
            throw new Exception($"Composite role result: {turnnoRole?.RelationCode}/{turnnoRole?.DirectionCode}/{turnnoRole?.SubjectQuery}/{turnnoRole?.ApplicationQuery}.");
        Check(Resolve("¿Qué roles tiene Vladimir en HINEBA?"), "ROLE_USER", "RIGHT_TO_LEFT", "vladimir", "HINEBA");
        var appUsers = Resolve("¿Qué usuarios están habilitados en SPEC005PQA_APP_A?");
        if (appUsers is not { RelationCode: "APPLICATION_USER", DirectionCode: "LEFT_TO_RIGHT", ApplicationQuery: "spec005pqa_app_a", ListEntityOnly: true })
            throw new Exception($"Enabled users intent differed: {appUsers?.RelationCode}/{appUsers?.DirectionCode}/{appUsers?.ApplicationQuery}/{appUsers?.ListEntityOnly}/{appUsers?.NeedsClarification}.");
        var selectedUser = Resolve("Dame los roles de SPEC006CHAT68QA_VLADY (SPEC006CHAT68QA_USER) en la aplicación SPEC006CHAT68QA App A.");
        if (selectedUser is not { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "SPEC006CHAT68QA_USER", ApplicationQuery: "SPEC006CHAT68QA App A" })
            throw new Exception($"Selected user relation differed: {selectedUser?.RelationCode}/{selectedUser?.DirectionCode}/{selectedUser?.SubjectQuery}/{selectedUser?.ApplicationQuery}; parsed={RagChatCatalogLanguage.ParseRelation("Dame los roles de SPEC006CHAT68QA_VLADY (SPEC006CHAT68QA_USER) en la aplicación SPEC006CHAT68QA App A.")?.SubjectQuery}.");
        var allCompanyApps = Resolve("Todas las aplicaciones habilitadas para SPEC006CHAT68QA Company.");
        if (allCompanyApps is not { RelationCode: "COMPANY_APPLICATION", DirectionCode: "LEFT_TO_RIGHT", CompanyQuery: "spec006chat68qa company" })
            throw new Exception("An explicit all-applications follow-up must retain its company relation and direction.");
        Check(Resolve("¿Qué roles tiene el usuario qa.chat68.vlady@example.test?"), "ROLE_USER", "RIGHT_TO_LEFT", "qa.chat68.vlady@example.test", null);
        Check(Resolve("¿Qué roles tiene el usuario SPEC006CHAT68QA_USER01?"), "ROLE_USER", "RIGHT_TO_LEFT", "SPEC006CHAT68QA_USER01", null);
        var selectedUserContext = new RagChatContext("APPLICATION_USER", "RIGHT_TO_LEFT", "qa.chat68.vlady@example.test", null,
            "SPEC006CHAT68QA_APP_A", true, DateTime.UtcNow.AddMinutes(2));
        var selectedRoles = (RagChatIntent?)resolver.Invoke(null, ["Roles", selectedUserContext]);
        if (selectedRoles is not { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "qa.chat68.vlady@example.test", ApplicationQuery: "SPEC006CHAT68QA_APP_A" })
            throw new Exception("The Roles follow-up must retain the selected user and application context.");
        var companyContext = new RagChatContext("COMPANY_APPLICATION", "LEFT_TO_RIGHT", null, "SPEC006CHAT68QA_COMPANY",
            null, false, DateTime.UtcNow.AddMinutes(2));
        var allAppsFollowup = (RagChatIntent?)resolver.Invoke(null, ["Todas", companyContext]);
        if (allAppsFollowup is not { RelationCode: "COMPANY_APPLICATION", DirectionCode: "LEFT_TO_RIGHT", CompanyQuery: "SPEC006CHAT68QA_COMPANY" })
            throw new Exception("Todas must preserve the active company-to-applications relation.");
        var roleContext = new RagChatContext("SCREEN_ROLE", "RIGHT_TO_LEFT", "SPEC006CHAT68QA_ADMIN", null,
            "SPEC006CHAT68QA_APP_A", false, DateTime.UtcNow.AddMinutes(2));
        var contextualScreens = (RagChatIntent?)resolver.Invoke(null, ["¿Qué pantallas concede este rol en esta aplicación?", roleContext]);
        if (contextualScreens is not { RelationCode: "SCREEN_ROLE", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "SPEC006CHAT68QA_ADMIN", ApplicationQuery: "SPEC006CHAT68QA_APP_A" })
            throw new Exception("A role-and-application follow-up must preserve both selected filters.");
        var usersOfRole = Resolve("Lístame usuarios del rol SPEC005PQA_ROLE_A");
        if (usersOfRole is not { RelationCode: "ROLE_USER", DirectionCode: "LEFT_TO_RIGHT", SubjectQuery: "SPEC005PQA_ROLE_A", NeedsClarification: false })
            throw new Exception("The approved role-to-users request should resolve without an unnecessary application clarification.");

        static void Check(RagChatIntent? intent, string relation, string direction, string subject, string? application)
        {
            if (intent is null || intent.RelationCode != relation || intent.DirectionCode != direction ||
                intent.SubjectQuery != subject || intent.ApplicationQuery != application || intent.NeedsClarification)
                throw new Exception($"Unexpected directed query result for {relation}, expected {subject}/{application}: {intent?.RelationCode}/{intent?.DirectionCode}/{intent?.SubjectQuery}/{intent?.ApplicationQuery}, clarify={intent?.NeedsClarification}.");
        }
    }
    private static void ApplicationUserAndRoleListingsResolveDeterministically()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var controller = typeof(RagMarVirtualController);
        var usersResolver = controller.GetMethod("TryResolveApplicationUserListingQuestion", flags)
            ?? throw new Exception("Application-user listing resolver was not found.");
        foreach (var question in new[]
        {
            "Tráeme todos los usuarios de HINEBA",
            "Lista los usuarios de la aplicación HINEBA",
            "Tráeme los usuarios de HINEBA y a qué tienen acceso"
        })
        {
            var users = (RagChatIntent?)usersResolver.Invoke(null, [question]);
            if (users is not { RelationCode: "APPLICATION_USER", DirectionCode: "LEFT_TO_RIGHT", ApplicationQuery: "hineba", SubjectQuery: null, ListEntityOnly: true })
                throw new Exception($"Application user listing resolved to the wrong relation or filter: {question}");
        }

        var namedUserResolver = controller.GetMethod("TryResolveNamedUserQuestion", flags)
            ?? throw new Exception("Deterministic named-user resolver was not found.");
        var namedUser = (RagChatIntent?)namedUserResolver.Invoke(null, ["Busca al usuario de Carlos Delgado"]);
        if (namedUser is not { RelationCode: "APPLICATION_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "Carlos Delgado", ListEntityOnly: false })
            throw new Exception("The named-user query must resolve without classifier-dependent wording or discard the de connector.");
        if (namedUserResolver.Invoke(null, ["Tráeme los usuarios de HINEBA"]) is not null)
            throw new Exception("An application-user list must not be captured as a named-user search.");

        var roleUserResolver = controller.GetMethod("TryResolveRoleUserQuestion", flags)
            ?? throw new Exception("Role-user question resolver was not found.");
        var roleUser = (RagChatIntent?)roleUserResolver.Invoke(null, ["El usuario vladyhm@gmail.com, ¿qué roles tiene en la aplicación EL FARO?"]);
        if (roleUser is not { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "vladyhm@gmail.com", ApplicationQuery: "ELFARO" })
            throw new Exception("The prefixed user-role question did not retain the exact email and canonical ELFARO filter.");
        var roleListingResolver = controller.GetMethod("TryResolveUserRoleListingQuestion", flags)
            ?? throw new Exception("User-role listing resolver was not found.");
        var roleListing = (RagChatIntent?)roleListingResolver.Invoke(null, ["Qué roles tiene vladyhm@gmail.com en REVANNCHA"]);
        if (roleListing is not { RelationCode: "ROLE_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "vladyhm@gmail.com", ApplicationQuery: "REVANNCHA", ListEntityOnly: false })
            throw new Exception("The email role query must resolve directly and preserve the REVANNCHA filter.");
        if (roleListingResolver.Invoke(null, ["Qué roles tiene TURNNO?"]) is not null)
            throw new Exception("An application-role catalog question must not be captured as a user-role query.");

        var roleResolver = controller.GetMethod("TryResolveRoleCatalogQuestion", flags)
            ?? throw new Exception("Application role catalog resolver was not found.");
        var roles = (RagChatIntent?)roleResolver.Invoke(null, ["¿Qué roles tiene TURNNO?"]);
        if (roles is not { RelationCode: "ROLE_DESCRIPTION", DirectionCode: "LEFT_TO_RIGHT", ApplicationQuery: "turnno", SubjectQuery: null })
            throw new Exception("The direct roles-by-application question must retain the TURNNO catalog filter.");

        if (usersResolver.Invoke(null, ["Dame las aplicaciones de HINEBA"]) is not null)
            throw new Exception("Application listing must not be mistaken for an application-user listing.");
    }

    private static void Chat68TargetedFix13IntentsResolveDeterministically()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var resolver = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", flags)
            ?? throw new Exception("Full deterministic chat resolver was not found.");
        RagChatIntent? Resolve(string query, RagChatContext? context = null) => (RagChatIntent?)resolver.Invoke(null, [query, context]);

        Check(Resolve("¿A qué aplicaciones tiene acceso SPEC006CHAT68QA_HOMONIMO?"), "APPLICATION_USER", "RIGHT_TO_LEFT", "SPEC006CHAT68QA_HOMONIMO", null);
        var singularRole = Resolve("¿Qué rol tiene qa.chat68.vlady@example.test en TURNNO?");
        if (singularRole is null)
        {
            var legacy = typeof(RagMarVirtualController).GetMethod("TryResolveUserRoleListingQuestion", flags)?.Invoke(null, ["¿Qué rol tiene qa.chat68.vlady@example.test en TURNNO?"]);
            var explicitRole = typeof(RagMarVirtualController).GetMethod("TryResolveExplicitUserRoleQuestion", flags)?.Invoke(null, ["¿Qué rol tiene qa.chat68.vlady@example.test en TURNNO?"]);
            throw new Exception($"Singular role pipeline null; legacy={legacy}; explicit={explicitRole}; rel={RagChatCatalogLanguage.ParseRelation("¿Qué rol tiene qa.chat68.vlady@example.test en TURNNO?")}.");
        }
        Check(singularRole, "ROLE_USER", "RIGHT_TO_LEFT", "qa.chat68.vlady@example.test", "TURNNO");
        Check(Resolve("¿Qué usuarios tiene el rol SPEC006CHAT68QA_FARO_ADMIN-ELFARO?"), "ROLE_USER", "LEFT_TO_RIGHT", "SPEC006CHAT68QA_FARO_ADMIN", "ELFARO");
        Check(Resolve("¿Qué usuarios tienen el rol SPEC006CHAT68QA_FARO_ADMIN de HINEBA?"), "ROLE_USER", "LEFT_TO_RIGHT", "SPEC006CHAT68QA_FARO_ADMIN", "HINEBA");

        var applicationUsers = Resolve("¿Qué usuarios están habilitados en esta aplicación SPEC006CHAT68QA App A?");
        if (applicationUsers is not { RelationCode: "APPLICATION_USER", DirectionCode: "LEFT_TO_RIGHT", ApplicationQuery: "SPEC006CHAT68QA App A", ListEntityOnly: true })
            throw new Exception($"Case49 explicit selected application was not preserved: {applicationUsers?.RelationCode}/{applicationUsers?.ApplicationQuery}/{applicationUsers?.SubjectQuery}/{applicationUsers?.ListEntityOnly}.");

        var userContext = new RagChatContext("APPLICATION_USER", "RIGHT_TO_LEFT", "qa.chat68.user01@example.test", null, null, false, DateTime.UtcNow.AddMinutes(2));
        var userApplications = Resolve("¿En qué aplicaciones está habilitado este usuario?", userContext);
        if (userApplications is not { RelationCode: "APPLICATION_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "qa.chat68.user01@example.test", ListEntityOnly: true })
            throw new Exception($"Case50 did not resolve from the selected USER context: {userApplications?.RelationCode}/{userApplications?.SubjectQuery}/{userApplications?.ListEntityOnly}.");

        var bareNamed = Resolve("Busca a Homonimo.");
        if (bareNamed is not { RelationCode: "APPLICATION_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "Homonimo", ListEntityOnly: false })
            throw new Exception($"Case54 named-user search was not deterministic: {bareNamed?.RelationCode}/{bareNamed?.SubjectQuery}/{bareNamed?.ListEntityOnly}.");

        var visibleScreens = Resolve("¿Qué pantallas puede ver Carlos Delgado SPEC006CHAT68QA en REVANNCHA?");
        if (visibleScreens is not { RelationCode: "USER_VISIBLE_SCREENS", DirectionCode: "LEFT_TO_RIGHT", SubjectQuery: "Carlos Delgado SPEC006CHAT68QA", ApplicationQuery: "REVANNCHA" })
            throw new Exception($"Case56 explicit user+application screens were not resolved: {visibleScreens?.RelationCode}/{visibleScreens?.DirectionCode}/{visibleScreens?.SubjectQuery}/{visibleScreens?.ApplicationQuery}.");

        static void Check(RagChatIntent? intent, string relation, string direction, string subject, string? application)
        {
            if (intent is null || intent.RelationCode != relation || intent.DirectionCode != direction || intent.SubjectQuery != subject || intent.ApplicationQuery != application || intent.NeedsClarification)
                throw new Exception($"Expected {relation}/{direction}/{subject}/{application}, got {intent?.RelationCode}/{intent?.DirectionCode}/{intent?.SubjectQuery}/{intent?.ApplicationQuery}, clarify={intent?.NeedsClarification}.");
        }
    }

    private static void Case50ExplicitUserApplicationsFrame()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var resolver = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", flags)
            ?? throw new Exception("Full deterministic chat resolver was not found.");
        RagChatIntent? Resolve(string query, RagChatContext? context = null) => (RagChatIntent?)resolver.Invoke(null, [query, context]);

        const string email = "qa.Chat68.User04@example.test";
        var explicitIntent = Resolve($"¿En qué aplicaciones está habilitado {email}?");
        if (explicitIntent is not
            {
                Intent: "query", RelationCode: "APPLICATION_USER", DirectionCode: "RIGHT_TO_LEFT",
                SubjectQuery: email, ApplicationQuery: null, ListEntityOnly: false,
                SourceEntityType: RagChatEntityType.USER, OutputEntityType: RagChatEntityType.APPLICATION,
                NeedsClarification: false
            })
            throw new Exception("An explicit USER email must resolve to only that user's enabled applications, preserving the email and relation direction.");

        var context = new RagChatContext("APPLICATION_USER", "RIGHT_TO_LEFT", email, null, null, false, DateTime.UtcNow.AddMinutes(2));
        var deicticIntent = Resolve("¿En qué aplicaciones está habilitado este usuario?", context);
        if (deicticIntent is not
            {
                RelationCode: "APPLICATION_USER", DirectionCode: "RIGHT_TO_LEFT",
                SubjectQuery: email, ApplicationQuery: null, ListEntityOnly: true
            })
            throw new Exception("The existing deictic follow-up must continue resolving from the live USER relation context.");

        var unrelatedContext = new RagChatContext("APPLICATION_USER", "LEFT_TO_RIGHT", null, "APP_A", null, false, DateTime.UtcNow.AddMinutes(2));
        var explicitOverridesContext = Resolve($"En qué aplicaciones está habilitado {email}", unrelatedContext);
        if (explicitOverridesContext is not { RelationCode: "APPLICATION_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: email, ApplicationQuery: null })
            throw new Exception("An explicit USER email must override unrelated selection context and must not acquire its application filter.");

        if (Resolve("¿En qué aplicaciones está habilitado este usuario?") is not null)
            throw new Exception("A deictic question without a valid USER context must not be turned into an invented subject.");
    }

    private static void Case62ApplicationScreenClarificationResumes()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var resolver = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", flags)
            ?? throw new Exception("Full deterministic chat resolver was not found.");
        RagChatIntent? Resolve(string query, RagChatContext? context = null) =>
            (RagChatIntent?)resolver.Invoke(null, [query, context]);

        var firstTurn = Resolve("¿Qué pantallas tiene la aplicación?");
        if (firstTurn is not
            {
                RelationCode: "APPLICATION_SCREEN", DirectionCode: "LEFT_TO_RIGHT",
                SourceEntityType: RagChatEntityType.APPLICATION, OutputEntityType: RagChatEntityType.SCREEN,
                NeedsClarification: true, ListEntityOnly: true
            })
            throw new Exception($"Case62 must retain an application-screen clarification context; got {firstTurn?.RelationCode}/{firstTurn?.DirectionCode}/clarify={firstTurn?.NeedsClarification}/followup={firstTurn?.ListEntityOnly}.");

        var context = new RagChatContext(firstTurn.RelationCode, firstTurn.DirectionCode,
            firstTurn.SubjectQuery, firstTurn.CompanyQuery, firstTurn.ApplicationQuery,
            firstTurn.ListEntityOnly, DateTime.UtcNow.AddMinutes(2));
        var followup = Resolve("HINEBA.", context);
        if (followup is not
            {
                Intent: "query", RelationCode: "APPLICATION_SCREEN", DirectionCode: "LEFT_TO_RIGHT",
                ApplicationQuery: "HINEBA", SubjectQuery: null, ListEntityOnly: false,
                NeedsClarification: false
            })
            throw new Exception($"Case62 follow-up must complete the application filter without another clarification; got {followup?.RelationCode}/{followup?.DirectionCode}/{followup?.ApplicationQuery}/clarify={followup?.NeedsClarification}.");
    }

    private static void HomonymClarificationProvidesSelectableUsers()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var build = typeof(RagMarVirtualController).GetMethod("BuildHomonymClarificationPresentation", flags)
            ?? throw new Exception("Selectable homonym clarification builder was not found.");
        var intent = new RagChatIntent("query", null, "vladyhm", null)
        {
            RelationCode = "APPLICATION_USER",
            DirectionCode = "RIGHT_TO_LEFT"
        };
        var rows = new[]
        {
            new RagExplorerRow("Vladyhm", "vladyhm", "HINEBA", "HINEBA", "Activa", "Activa", null, null,
                "00000000-0000-4000-8000-000000000101", "00000000-0000-4000-8000-000000000201", "HINEBA"),
            new RagExplorerRow("testdeusuario", "testdeusuario", "HINEBA", "HINEBA", "Activa", "Activa", null, null,
                "00000000-0000-4000-8000-000000000102", "00000000-0000-4000-8000-000000000201", "HINEBA")
        };
        var emails = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        { ["vladyhm"] = "vladyhm@gmail.com", ["testdeusuario"] = "testdeusuario@hotmail.com" };
        var presentation = (RagChatPresentation)build.Invoke(null, [intent, rows, emails])!;
        var fragments = presentation.SelectableContent?.Items?.SelectMany(item => item).ToArray() ?? [];
        var references = fragments.Where(fragment => fragment.Entity is not null).Select(fragment => fragment.Entity!).ToArray();
        if (presentation.Kind != "clarification" || presentation.SelectionVersion != 1 ||
            references.Length != 2 || references.Any(reference => reference.EntityType != RagChatEntityType.USER) ||
            references.Select(reference => reference.EntityId).Distinct().Count() != 2 ||
            references.Select(reference => reference.DisplayLabel).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 2 ||
            !references.Any(reference => reference.DisplayLabel == "vladyhm@gmail.com" && reference.InsertionText == "vladyhm@gmail.com") ||
            !references.Any(reference => reference.DisplayLabel == "testdeusuario@hotmail.com" && reference.InsertionText == "testdeusuario@hotmail.com") ||
            fragments.Where(fragment => fragment.Entity is not null).Any(fragment => fragment.Text.Contains("vladyhm", StringComparison.OrdinalIgnoreCase) && !fragment.Text.Contains("@", StringComparison.Ordinal)))
            throw new Exception("Homonym clarification must expose two distinct, selectable USER identities.");
    }

    private static void Chat68UserApplicationHomonymsResolveByIdentity()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        const string alias = "SPEC006CHAT68QA_HOMONIMO";
        var resolve = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", flags)
            ?? throw new Exception("Deterministic chat resolver was not found.");
        foreach (var question in new[]
        {
            $"¿Qué aplicaciones tiene acceso {alias}?",
            $"¿A qué aplicaciones tiene acceso {alias}?"
        })
        {
            var intent = (RagChatIntent?)resolve.Invoke(null, [question, null]);
            if (intent is not { RelationCode: "APPLICATION_USER", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: alias, ApplicationQuery: null })
                throw new Exception("Chat68 cases 09/10 must resolve to the same application-membership lookup for the explicit homonym alias.");
        }

        const string user01 = "SPEC006CHAT68QA_USER01";
        const string user02 = "SPEC006CHAT68QA_USER02";
        const string email01 = "qa.chat68.01@example.test";
        const string email02 = "qa.chat68.02@example.test";
        var lookupSubjects = new List<string?>();
        var resolveEmails = typeof(RagMarVirtualController).GetMethod("ResolveHomonymEmailsAsync", flags)
            ?? throw new Exception("Homonym email resolver was not found.");
        var callback = new Func<RagChatIntent, CancellationToken, Task<IReadOnlyList<RagExplorerRow>>>((intent, _) =>
        {
            if (intent.RelationCode != "USER_EMAIL" || intent.DirectionCode != "LEFT_TO_RIGHT" ||
                intent.SourceEntityType != RagChatEntityType.USER)
                throw new Exception("Each resolved homonym must use the authorized USER_EMAIL direction.");
            lookupSubjects.Add(intent.SubjectQuery);
            var email = intent.SubjectQuery == user01 ? email01 : intent.SubjectQuery == user02 ? email02 : null;
            IReadOnlyList<RagExplorerRow> rows = email is null
                ? []
                : [new RagExplorerRow(intent.SubjectQuery, intent.SubjectQuery, null, null, "Activa", null, email, null)];
            return Task.FromResult(rows);
        });
        var lookupTask = (Task<IReadOnlyDictionary<string, string>>?)resolveEmails.Invoke(null,
            [new string?[] { user01, user02 }, callback, CancellationToken.None])
            ?? throw new Exception("Homonym email resolver did not return a task.");
        var emails = lookupTask.GetAwaiter().GetResult();
        if (lookupSubjects.Count != 2 || !lookupSubjects.Contains(user01) || !lookupSubjects.Contains(user02) ||
            lookupSubjects.Contains(alias) || emails.Count != 2 || emails[user01] != email01 || emails[user02] != email02)
            throw new Exception("Homonym email resolution must query each matched identity, never the ambiguous alias.");

        var buildPresentation = typeof(RagMarVirtualController).GetMethod("BuildHomonymClarificationPresentation", flags)
            ?? throw new Exception("Homonym presentation builder was not found.");
        var intentForPresentation = new RagChatIntent("query", null, alias, null)
        {
            RelationCode = "APPLICATION_USER", DirectionCode = "RIGHT_TO_LEFT",
            SourceEntityType = RagChatEntityType.USER, OutputEntityType = RagChatEntityType.APPLICATION
        };
        var rows = new[]
        {
            new RagExplorerRow("Spec006 Chat68 Homonimo", user01, "App A", "SPEC006CHAT68QA_APP_A", "Activa", "Activa", null, null, "synthetic-user01", "synthetic-app-a"),
            new RagExplorerRow("Spec006 Chat68 Homonimo", user02, "App B", "SPEC006CHAT68QA_APP_B", "Activa", "Activa", null, null, "synthetic-user02", "synthetic-app-b")
        };
        var validateOrigin = typeof(RagMarVirtualController).GetMethod("ValidateExplicitOrigin", flags)
            ?? throw new Exception("Explicit source validation was not found.");
        var validation = validateOrigin.Invoke(null, [intentForPresentation, rows])
            ?? throw new Exception("Explicit source validation returned null.");
        var clarification = (string?)validation.GetType().GetProperty("Clarification")?.GetValue(validation);
        var shouldBuild = typeof(RagMarVirtualController).GetMethod("ShouldBuildSelectableUserHomonymClarification", flags)
            ?? throw new Exception("Selectable homonym guard was not found.");
        if (string.IsNullOrWhiteSpace(clarification) ||
            !(bool)shouldBuild.Invoke(null, [intentForPresentation, rows])!)
            throw new Exception("A partial display-name alias matching multiple USER identities must use selectable homonym clarification.");
        var presentation = (RagChatPresentation?)buildPresentation.Invoke(null, [intentForPresentation, rows, emails])
            ?? throw new Exception("Homonym clarification presentation was not produced.");
        var references = presentation.SelectableContent?.Items?.SelectMany(item => item)
            .Where(fragment => fragment.Entity?.EntityType == RagChatEntityType.USER)
            .Select(fragment => fragment.Entity!).ToArray() ?? [];
        if (presentation.Kind != "clarification" || references.Length != 2 ||
            references.Select(reference => reference.EntityId).Distinct().Count() != 2 ||
            !references.Any(reference => reference.DisplayLabel == email01 && reference.InsertionText == email01) ||
            !references.Any(reference => reference.DisplayLabel == email02 && reference.InsertionText == email02))
            throw new Exception("Cases 09/10 must return two distinct selectable USER references with email-only labels and insertions.");
    }
    private static void RoleDescriptionQueryIsResolvedAndPresented()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var resolve = typeof(RagMarVirtualController).GetMethod("TryResolveRoleDescriptionQuestion", flags)
            ?? throw new Exception("Role-description resolver was not found.");
        var intent = (RagChatIntent?)resolve.Invoke(null, ["Dame la descripcion del ROL User"]);
        if (intent is not { RelationCode: "ROLE_DESCRIPTION", DirectionCode: "LEFT_TO_RIGHT", SubjectQuery: "User", ApplicationQuery: null })
            throw new Exception("A role-description request must resolve to the role catalog, not a user lookup.");

        var appScoped = (RagChatIntent?)resolve.Invoke(null, ["Dame la descripcion del ROL User en la aplicacion EL FARO"]);
        if (appScoped is not { RelationCode: "ROLE_DESCRIPTION", SubjectQuery: "User", ApplicationQuery: "ELFARO" })
            throw new Exception("The optional application filter must be canonicalized.");
        var appScopedAlias = (RagChatIntent?)resolve.Invoke(null, ["Dame la descripcion del ROL User en EL FARO"]);
        if (appScopedAlias is not { RelationCode: "ROLE_DESCRIPTION", SubjectQuery: "User", ApplicationQuery: "ELFARO" })
            throw new Exception("The role description resolver must accept the direct EL FARO application alias.");

        var resolveDeterministic = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", flags)
            ?? throw new Exception("Deterministic intent resolver was not found.");
        var routed = (RagChatIntent?)resolveDeterministic.Invoke(null, ["Dame la descripcion del ROL User en la aplicacion EL FARO", null]);
        if (routed is not { RelationCode: "ROLE_DESCRIPTION", DirectionCode: "LEFT_TO_RIGHT", SubjectQuery: "User", ApplicationQuery: "ELFARO" })
            throw new Exception("Explicit role-description requests must not be shadowed by the generic APPLICATION_ROLE parser.");

        var project = typeof(RagMarVirtualController).GetMethod("ProjectAnswer", flags)
            ?? throw new Exception("Answer projector was not found.");
        var rows = new[]
        {
            new RagExplorerRow("User", "1", null, null, null, null, "Rol para uso del público de la aplicación", null, "1", null, "El Faro"),
            new RagExplorerRow("User", "2", null, null, null, null, "Rol público de otra aplicación", null, "2", null, "HINEBA")
        };
        var response = (RagChatPresentation)project.Invoke(null, [intent!, rows])!;
        if (response.Heading != "Descripciones de roles" || response.Groups is not { Count: 2 } groups ||
            groups[0].CommonAttributes != "Descripción: Rol para uso del público de la aplicación" ||
            groups[1].CommonAttributes != "Descripción: Rol público de otra aplicación" ||
            groups.Any(group => group.Items.Count != 0))
            throw new Exception("The answer must show the role description once per application-specific role.");

        var rolesByUser = (RagChatPresentation)project.Invoke(null, [new RagChatIntent("query", null, null, null)
        {
            RelationCode = "ROLE_USER", DirectionCode = "RIGHT_TO_LEFT"
        }, new[] { new RagExplorerRow("Vladimir", "vladyhm@example.test", "ADMIN", "ADMIN", null, null, "Rol para uso del público de la aplicación", null, "u1", "r1", "TURNNO") }])!;
        if (rolesByUser.Groups is not { Count: 1 } roleGroups ||
            roleGroups[0].CommonAttributes is not null ||
            roleGroups[0].Items is not [var roleItem] ||
            !roleItem.Contains("Descripción: Rol para uso del público de la aplicación", StringComparison.Ordinal) ||
            roleItem.Contains("Estado de los resultados", StringComparison.Ordinal))
            throw new Exception("Role results must retain their content and omit empty result-state headings.");

        var roleReference = rolesByUser.SelectableContent?.Groups?.FirstOrDefault()?.Items.FirstOrDefault()?.FirstOrDefault()?.Entity;
        if (roleReference is not { EntityType: RagChatEntityType.ROLE, DisplayLabel: "ADMIN-TURNNO", InsertionText: "ADMIN-TURNNO" } ||
            roleReference.EntityId == Guid.Empty)
            throw new Exception("Selecting a role must expose its application-scoped box and insertion label.");
    }

    private static void PresentationUsesSafeGrouping()
    {
        var method = typeof(RagMarVirtualController).GetMethod("ProjectAnswer", BindingFlags.NonPublic | BindingFlags.Static)!;
        var intent = new RagChatIntent("query", null, null, null) { RelationCode = "APPLICATION_SCREEN" };
        var rows = new[]
        {
            new RagExplorerRow("Mismo nombre", "APP_A", "Inventario", "INV", "Activa", "Activa", "/inventario", null, "a", "1"),
            new RagExplorerRow("Mismo nombre", "APP_A", "Inventario", "INV2", "Activa", "Inactiva", "/inventario-2", null, "a", "2"),
            new RagExplorerRow("Mismo nombre", "APP_B", "Caja", "CAJA", "Activa", "Activa", "/caja", null, "b", "3")
        };
        RagChatPresentation Project(RagChatIntent request, RagExplorerRow[] input) =>
            (RagChatPresentation)method.Invoke(null, [request, input])!;

        var result = Project(intent, rows);
        if (result.Groups is not { Count: 2 } groups || groups[0].Items.Count != 2 ||
            groups[0].CommonAttributes is not null || groups[1].CommonAttributes is not null ||
            groups.Any(group => group.Heading.Contains("(Activa)", StringComparison.OrdinalIgnoreCase)) ||
            groups.SelectMany(group => group.Items).Any(item => item.Contains(" · Activa", StringComparison.OrdinalIgnoreCase)) ||
            !groups[0].Items[1].Contains("Inactiva") || groups.SelectMany(g => g.Items).Any(i => i.Contains('/')))
            throw new Exception("Grouping, states or default field filtering differed from the contract.");

        var detailed = Project(intent with { IncludeCodes = true, IncludeRoutes = true }, rows);
        if (!detailed.Groups![0].Items[0].Contains("(INV)") || !detailed.Groups[0].Items[0].Contains("/inventario"))
            throw new Exception("Permitted requested screen details were omitted.");

        if (Project(intent, []) is not { Kind: "empty", Groups: null, Items: null })
            throw new Exception("Empty response should have no result heading groups.");

        var usersIntent = new RagChatIntent("query", null, null, null)
        {
            RelationCode = "APPLICATION_USER", DirectionCode = "LEFT_TO_RIGHT"
        };
        var users = Project(usersIntent,
        [new RagExplorerRow("HINEBA", "HINEBA", "Humberto", "gerencia@hineba.com", "Activa", "Activa", null, null)]);
        if (users.Groups is not { Count: 1 } userGroups || userGroups[0].Items is not ["gerencia@hineba.com (Humberto)"])
            throw new Exception("User results must use UserName followed by Name in parentheses.");
    }

    private static void ApplicationUserListClarificationDependsOnScope()
    {
        var rows = new[]
        {
            new RagExplorerRow("HINEBA", "HINEBA", "SPEC006 User A", "synthetic-user-a", "Activa", "Activa", null, null,
                "synthetic-app-hineba-id", "synthetic-user-a-id"),
            new RagExplorerRow("HINEBA", "HINEBA", "SPEC006 User B", "synthetic-user-b", "Activa", "Activa", null, null,
                "synthetic-app-hineba-id", "synthetic-user-b-id")
        };
        var scopedIntent = ResolveCatalogQuestion("Tráeme todos los usuarios de HINEBA", null);
        if (scopedIntent is null || scopedIntent.RelationCode != "APPLICATION_USER" ||
            scopedIntent.DirectionCode != "LEFT_TO_RIGHT" ||
            !string.Equals(scopedIntent.ApplicationQuery, "HINEBA", StringComparison.OrdinalIgnoreCase) ||
            !scopedIntent.ListEntityOnly || scopedIntent.NeedsClarification)
            throw new Exception($"The approved HINEBA wording must resolve the explicit application before formatting its result list; got {scopedIntent?.RelationCode}/{scopedIntent?.DirectionCode}/{scopedIntent?.ApplicationQuery}/list={scopedIntent?.ListEntityOnly}/clarify={scopedIntent?.NeedsClarification}.");
        var method = typeof(RagMarVirtualController).GetMethod("FormatAnswer", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("Answer formatter was not found.");
        var scopedAnswer = (string?)method.Invoke(null, [scopedIntent, rows]) ?? string.Empty;
        if (!scopedAnswer.Contains("Usuarios disponibles", StringComparison.Ordinal) ||
            scopedAnswer.Contains("¿De cuál quieres consultar usuarios?", StringComparison.Ordinal) ||
            !scopedAnswer.Contains("synthetic-user-a", StringComparison.Ordinal) ||
            !scopedAnswer.Contains("synthetic-user-b", StringComparison.Ordinal))
            throw new Exception("A resolved HINEBA user list must finish with its synthetic results and no follow-up question.");

        var unscopedIntent = scopedIntent with { ApplicationQuery = null };
        var unscopedAnswer = (string?)method.Invoke(null, [unscopedIntent, rows]) ?? string.Empty;
        if (!unscopedAnswer.Contains("¿De cuál quieres consultar usuarios?", StringComparison.Ordinal))
            throw new Exception("A user list without an identified application must retain the application clarification.");
    }
    private static void ExpiredContextIsIgnored()
    {
        var context = new RagChatContext("ROLE_USER", "RIGHT_TO_LEFT", "Vladimir", null, null, false, DateTime.UtcNow.AddSeconds(-1));
        if (Resolve("Roles", context) is not null) throw new Exception("Expired context was reused.");
    }

    private static void Case04NamedUserFollowupPreservesContext()
    {
        var preparation = ResolveCatalogQuestion("Busca al usuario de Carlos Delgado en REVANNCHA", null);
        if (preparation is not
            {
                RelationCode: "APPLICATION_USER", DirectionCode: "LEFT_TO_RIGHT",
                SubjectQuery: "Carlos Delgado", ApplicationQuery: "REVANNCHA", ListEntityOnly: false,
                SourceEntityType: RagChatEntityType.APPLICATION, OutputEntityType: RagChatEntityType.USER,
                NeedsClarification: false
            })
            throw new Exception($"Case04 preparation must resolve app-to-users and preserve the explicit application/name filters; got {preparation?.RelationCode}/{preparation?.DirectionCode}/{preparation?.SubjectQuery}/{preparation?.ApplicationQuery}.");

        var context = new RagChatContext("APPLICATION_USER", "LEFT_TO_RIGHT", "Carlos Santiago", null,
            "REVANNCHA", false, DateTime.UtcNow.AddMinutes(5));
        var followup = Resolve("Delgado.", context);
        if (followup is not
            {
                RelationCode: "APPLICATION_USER", DirectionCode: "LEFT_TO_RIGHT",
                SubjectQuery: "Carlos Santiago Delgado", ApplicationQuery: "REVANNCHA", ListEntityOnly: false,
                NeedsClarification: false
            })
            throw new Exception($"Case04 short name follow-up must refine the active USER lookup and retain its app filter, got {followup?.RelationCode}/{followup?.DirectionCode}/{followup?.SubjectQuery}/{followup?.ApplicationQuery}.");

        var duplicateToken = Resolve("Delgado", context with { SubjectQuery = "Carlos Santiago Delgado" });
        if (duplicateToken is not { SubjectQuery: "Carlos Santiago Delgado", ApplicationQuery: "REVANNCHA" })
            throw new Exception("A name token already present in context must not be duplicated or discard its application filter.");

        if (Resolve("Delgado.", null) is not null)
            throw new Exception("A bare name follow-up without live relational context must not invent an identity or filter.");
        if (Resolve("Delgado.", context with { ExpiresAtUtc = DateTime.UtcNow.AddSeconds(-1) }) is not null)
            throw new Exception("An expired user lookup context must not be reused by a short name follow-up.");

        var unknownApplication = ResolveCatalogQuestion("Busca al usuario de Carlos Delgado en APP_NO_AUTORIZADA", null);
        if (unknownApplication is not { RelationCode: "NONE", NeedsClarification: true } ||
            unknownApplication.SubjectQuery is not null || unknownApplication.ApplicationQuery is not null)
            throw new Exception($"An unknown explicit application must be clarified instead of broadening the named-user search; got {unknownApplication?.RelationCode}/{unknownApplication?.DirectionCode}/{unknownApplication?.SubjectQuery}/{unknownApplication?.ApplicationQuery}/{unknownApplication?.NeedsClarification}.");

        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var validateOrigin = typeof(RagMarVirtualController).GetMethod("ValidateExplicitOrigin", flags)
            ?? throw new Exception("Explicit source validation was not found.");
        var scopedUsers = new RagChatIntent("query", null, "Carlos Delgado", null)
        {
            RelationCode = "APPLICATION_USER", DirectionCode = "LEFT_TO_RIGHT",
            SourceEntityType = RagChatEntityType.APPLICATION, OutputEntityType = RagChatEntityType.USER,
            ApplicationQuery = "REVANNCHA"
        };
        var matches = new[]
        {
            new RagExplorerRow("REVANNCHA", "REVANNCHA", "Carlos Delgado", "synthetic-user-match", "Activa", "Activa", null, null,
                "synthetic-app-revanncha-id", "synthetic-user-match-id"),
            new RagExplorerRow("HINEBA", "HINEBA", "Carlos Delgado", "synthetic-user-other", "Activa", "Activa", null, null,
                "synthetic-app-hineba-id", "synthetic-user-other-id")
        };
        var validation = validateOrigin.Invoke(null, [scopedUsers, matches])
            ?? throw new Exception("Explicit source validation returned null.");
        var validationRows = (IReadOnlyList<RagExplorerRow>?)validation.GetType().GetProperty("Rows")?.GetValue(validation);
        var clarification = (string?)validation.GetType().GetProperty("Clarification")?.GetValue(validation);
        if (validationRows is not { Count: 1 } || validationRows[0].RightCode != "synthetic-user-match" || clarification is not null)
            throw new Exception("An explicit REVANNCHA filter on APPLICATION_USER/LEFT_TO_RIGHT must retain only the matching USER result and avoid cross-application clarification.");
    }

    private static RagChatIntent? Resolve(string question, RagChatContext? context)
    {
        var method = typeof(RagMarVirtualController).GetMethod("TryFollowUp", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("Followup resolver was not found.");
        return (RagChatIntent?)method.Invoke(null, [question, context]);
    }

    private static RagChatIntent? ResolveCatalogQuestion(string question, RagChatContext? context)
    {
        var method = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("Deterministic resolver was not found.");
        return (RagChatIntent?)method.Invoke(null, [question, context]);
    }
}


