using System.Reflection;
using System.Text.Json;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Models.RagMarVirtual;

public static class Spec006SelectablePresentationTests
{
    public static readonly (string Name, Action Test)[] All =
    [
        ("SPEC006 catalog returns selectable application references", ApplicationReferencesAreStructured),
        ("SPEC006 catalog maps all six entity types", AllSixEntityTypesAreMapped),
        ("SPEC006 global user catalog keeps selectable references email-only", GlobalUserCatalogUsesEmailOnlyReferences),
        ("SPEC006 case48 role-user follow-up retains email and application filters", Case48RoleUserFollowupKeepsEmailAndApplication),
        ("SPEC006 case49 application-user list resolves email-only USER references", Case49ApplicationUserListUsesEmailOnlyReferences),
        ("SPEC006 Q-011 preserves answer text while Q023-07/11/19 USER shortcuts use email", Q023UserAnswerTextRemainsOriginal),
        ("SPEC006 catalog prompts resolve all six entity listings deterministically", GenericCatalogPromptsResolveCorrectly),
        ("SPEC007 company code lookup uses global catalog without application links", CompanyCodeLookupUsesGlobalCatalog),
        ("SPEC010 application name lookup uses shared verbs and the live catalog", ApplicationNameLookupUsesGlobalCatalog),
        ("SPEC010 named role screen queries use all shared listing verbs", NamedRoleScreenLookupUsesSharedVerbs),
        ("SPEC007 accented company codes preserve CI_AS distinction", AccentedCompanyCodesRemainDistinct),
        ("SPEC007 typo user follow-up retains current application filter", TypoUserFollowupKeepsApplicationFilter),
        ("SPEC007 busca catalog pairs reuse deterministic canonical resolution", Spec007BuscaQueryAliasesTests.CatalogPairs),
        ("SPEC007 busca role and relation aliases preserve exact filters", Spec007BuscaQueryAliasesTests.RoleAndRelationFilters),
        ("SPEC007 busca read aliases keep capture point lookup and context separate", Spec007BuscaQueryAliasesTests.CapturePointLookupAndContextStaySeparate),
        ("SPEC007 QUERY005 application metadata is not screen identity", Spec007ScreenIdentityTests.ApplicationMetadataIsNotScreenIdentity),
        ("SPEC007 QUERY005 exact screen code and title remain valid", Spec007ScreenIdentityTests.ExactScreenCodeOrTitleRemainValid),
        ("SPEC007 QUERY005 screen homonyms retain application scope", Spec007ScreenIdentityTests.ScreenHomonymsStillRequireApplication),
        ("SPEC007 QUERY006 raw screen homonyms ask for application", Spec007ScreenIdentityTests.RawScreenHomonymsRequireApplication),
        ("SPEC007 QUERY006 raw screen scope preserves its complete role set", Spec007ScreenIdentityTests.RawScreenScopeKeepsOnlyItsRoleSet),
        ("SPEC007 QUERY007 raw screen role scope changes selection label only", Spec007RoleScopeLabelTests.RawScreenRoleScopeChangesOnlySelectionLabel),
        ("SPEC007 QUERY007 role label enrichment preserves approved opaque ID", Spec007RoleScopeLabelTests.RoleLabelEnrichmentPreservesExistingOpaqueId),
        ("SPEC007 D005 exact application code wins over fuzzy screen title", Spec007D005ApplicationRoleTests.ExactCodeWinsOverFuzzyScreen),
        ("SPEC007 D005 exact application and screen collision clarifies", Spec007D005ApplicationRoleTests.ExactAppScreenCollisionClarifies),
        ("SPEC007 D005 exact code matching preserves screen fallback", Spec007D005ApplicationRoleTests.MatchingPreservesExactCodeAndScreenFallback),
        ("SPEC007 D005 explicit frames and company capture stay separate", Spec007D005ApplicationRoleTests.ExplicitFramesAndCaptureStayOutside),
        ("SPEC007 D005 duplicate application codes never pick first", Spec007D005ApplicationRoleTests.DuplicateAppCodesNeverPickFirst),
        ("SPEC007 D005 catalog failure and cancellation never fall back", Spec007D005ApplicationRoleTests.CatalogFailureOrCancellationNeverFallsBack),
        ("SPEC006 filtered catalog prompts are not captured by generic listing", FilteredCatalogPromptsRemainSpecific),
        ("SPEC006 users by role preserve exact role and application", UsersByRolePreserveBothFilters),
        ("SPEC006 role labels split role and application from structured text", RoleLabelsResolveBothParts),
        ("SPEC006 role lookup by email works across application groups", RolesByEmailResolveDeterministically),
        ("SPEC006 resolved role intents project the expected results", ResolvedRoleIntentsProjectCorrectly),
        ("SPEC006 role-user grouping header and role rows remain independently selectable", RoleUserHeaderAndRoleAreSelectable),
        ("SPEC006 screen-role inverse results keep both role header and screen item selectable", ScreenRoleInverseKeepsBothReferences),
        ("SPEC006 device presentation repairs mojibake version text without changing valid UTF-8", DeviceVersionTextIsRepairedInApiPresentation),
        ("SPEC006 catalog preserves homonymous result identity", HomonymsStayDistinct),
        ("SPEC006 catalog hides source keys and sensitive device identifiers", SourceIdentifiersAreNotExposed),
        ("SPEC006 catalog keeps old responses compatible", LegacyResponsesRemainValid),
        ("SPEC006 catalog serializes and reopens selectable metadata", SelectableMetadataRoundTrips),
        ("SPEC006 catalog serializes and reopens legacy history", LegacyHistoryRoundTrips)
    ];

    private static RagChatPresentation Project(RagChatIntent intent, params RagExplorerRow[] rows)
    {
        var method = typeof(RagMarVirtualController).GetMethod("ProjectAnswer", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("ProjectAnswer was not found.");
        return (RagChatPresentation)method.Invoke(null, [intent, rows])!;
    }

    private static RagChatIntent? Resolve(string methodName, string question)
    {
        var method = typeof(RagMarVirtualController).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception($"{methodName} was not found.");
        return (RagChatIntent?)method.Invoke(null, [question]);
    }

    private static RagChatIntent? ResolveDeterministic(string question)
    {
        var method = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("ResolveDeterministicIntent was not found.");
        return (RagChatIntent?)method.Invoke(null, [question, null]);
    }

    private static void Case48RoleUserFollowupKeepsEmailAndApplication()
    {
        const string email = "qa.chat68.vlady@example.test";
        const string app = "SPEC006CHAT68QA App A";
        var normalizer = typeof(RagMarVirtualController).GetMethod("NormalizeRoleUserLookup", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("NormalizeRoleUserLookup was not found.");
        var classified = new RagChatIntent("query", null, null, null) { RelationCode = "ROLE_USER", DirectionCode = "LEFT_TO_RIGHT" };
        var intent = (RagChatIntent)normalizer.Invoke(null,
            [$"que roles tiene {email} en la aplicacion {app}", classified])!;
        if (intent.RelationCode != "ROLE_USER" || intent.DirectionCode != "RIGHT_TO_LEFT" || intent.SubjectQuery != email ||
            !string.Equals(intent.ApplicationQuery, app, StringComparison.OrdinalIgnoreCase) || intent.ListEntityOnly)
            throw new Exception("Case48 must retain the exact email and semantically identical App A filter as a ROLE_USER right-to-left query.");

        var row = new RagExplorerRow("Vlady QA SPEC006CHAT68QA", "SPEC006CHAT68QA_USER", "Admin", "SPEC006CHAT68QA_ADMIN",
            "Active", "Active", null, null, "synthetic-user-04", "synthetic-admin-role", app);
        var projector = typeof(RagMarVirtualController).GetMethod("ProjectAnswerWithUserEmailMap", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("ProjectAnswerWithUserEmailMap was not found.");
        var result = (RagChatPresentation)projector.Invoke(null, [intent, new[] { row },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["SPEC006CHAT68QA_USER"] = email }])!;
        if (result.Kind != "results" || result.Groups is not { Count: 1 } groups ||
            !groups[0].Heading.Contains("Vlady QA", StringComparison.Ordinal) ||
            !groups[0].Heading.Contains(app, StringComparison.Ordinal) ||
            groups[0].Items is not { Count: 1 } items || !items[0].Contains("Admin", StringComparison.Ordinal))
            throw new Exception("Case48 must project the single expected Admin role under the USER04/App A group after the email-only follow-up.");

    }

    private static void Case49ApplicationUserListUsesEmailOnlyReferences()
    {
        const string app = "SPEC006CHAT68QA App A";
        const string user01 = "SPEC006CHAT68QA_USER01";
        const string user04 = "SPEC006CHAT68QA_USER";
        const string email01 = "qa.chat68.01@example.test";
        const string email04 = "qa.chat68.vlady@example.test";
        const string question = "¿Qué usuarios están habilitados en esta aplicación SPEC006CHAT68QA App A?";
        var resolver = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("ResolveDeterministicIntent was not found.");
        var resolved = (RagChatIntent?)resolver.Invoke(null, [question, null]);
        if (resolved is not { RelationCode: "APPLICATION_USER", DirectionCode: "LEFT_TO_RIGHT", ListEntityOnly: true } ||
            resolved.ApplicationQuery != app || resolved.SubjectQuery is not null)
            throw new Exception("Case49 must route application-to-users with its exact explicit application filter.");

        var intent = new RagChatIntent("query", null, null, app)
        {
            RelationCode = "APPLICATION_USER",
            DirectionCode = "LEFT_TO_RIGHT",
            ApplicationQuery = app,
            ListEntityOnly = true
        };
        var controllerType = typeof(RagMarVirtualController);
        var emailLookup = controllerType.GetMethod("FindEmailByUserNameAsync", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new Exception("FindEmailByUserNameAsync was not found.");
        var shouldResolve = controllerType.GetMethod("ShouldResolveUserEmailReference", BindingFlags.NonPublic | BindingFlags.Static);
        if (shouldResolve is not null && !(bool)shouldResolve.Invoke(null, [intent])!)
            throw new Exception("Case49 must resolve USER_EMAIL for its explicit App A listing.");

        var rows = new[]
        {
            new RagExplorerRow(app, "SPEC006CHAT68QA_APP_A", "Spec006 Chat68 Homonimo", user01, "Active", "Active", null, null, "synthetic-app-a", "synthetic-user-01", app),
            new RagExplorerRow(app, "SPEC006CHAT68QA_APP_A", "SPEC006CHAT68QA_VLADY", user04, "Active", "Active", null, null, "synthetic-app-a", "synthetic-user-04", app)
        };
        var emails = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [user01] = email01, [user04] = email04 };
        var projector = controllerType.GetMethod("ProjectAnswerWithUserEmailMap", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("ProjectAnswerWithUserEmailMap was not found.");
        var result = (RagChatPresentation)projector.Invoke(null, [intent, rows, emails])!;
        var selectable = result.SelectableContent?.Items ?? throw new Exception("Case49 lost the selectable user cards.");
        var references = selectable.SelectMany(item => item).Select(fragment => fragment.Entity)
            .Where(entity => entity is not null).Cast<RagChatEntityReference>().ToArray();
        var selectedText = selectable.SelectMany(item => item).Select(fragment => fragment.Text).ToArray();
        if (result.Heading != "Usuarios disponibles" || result.Items is null || !result.Items.Contains($"{user01} (Spec006 Chat68 Homonimo)") || !result.Items.Contains($"{user04} (SPEC006CHAT68QA_VLADY)") ||
            references.Length != 2 || references.Any(reference => reference.EntityType != RagChatEntityType.USER || reference.EntityId == Guid.Empty ||
                reference.DisplayLabel is not (email01 or email04) || reference.InsertionText is not (email01 or email04)) ||
            references.Select(reference => reference.EntityId).Distinct().Count() != 2 ||
            selectedText.Length != 2 || !selectedText.Contains($"{user01} (Spec006 Chat68 Homonimo)") ||
            !selectedText.Contains($"{user04} (SPEC006CHAT68QA_VLADY)"))
            throw new Exception("Case49 must render each original USER row once and keep email-only selection metadata.");

        var missingEmail = (RagChatPresentation)projector.Invoke(null, [intent, rows,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [user01] = email01 }])!;
        var missingRefs = missingEmail.SelectableContent?.Items?.SelectMany(item => item).Where(fragment => fragment.Entity is not null).ToArray() ?? [];
        if (missingRefs.Length != 1 || missingRefs.Any(fragment => fragment.Entity?.EntityId == Guid.Empty || fragment.Entity?.EntityType != RagChatEntityType.USER ||
            fragment.Entity?.DisplayLabel != email01 || fragment.Entity?.InsertionText != email01))
            throw new Exception("Case49 must not create an alias fallback USER reference when a valid email is unavailable.");
    }

    private static void Q023UserAnswerTextRemainsOriginal()
    {
        const string username = "SPEC006CHAT68QA_USER";
        const string displayName = "Vlady QA SPEC006CHAT68QA";
        const string email = "qa.chat68.vlady@example.test";
        var cases = new[]
        {
            (Case: "Q023-07", Intent: new RagChatIntent("query", null, null, null)
                { RelationCode = "APPLICATION_USER", DirectionCode = "LEFT_TO_RIGHT", ApplicationQuery = "SPEC006CHAT68QA_APP_A" },
             Row: new RagExplorerRow("SPEC006CHAT68QA App A", "SPEC006CHAT68QA_APP_A", displayName, username,
                 "Active", "Active", null, null, "synthetic-app-a", "synthetic-user-04", "SPEC006CHAT68QA App A")),
            (Case: "Q023-11", Intent: new RagChatIntent("query", null, null, null)
                { RelationCode = "ROLE_USER", DirectionCode = "LEFT_TO_RIGHT", SubjectQuery = "SPEC006CHAT68QA_ADMIN", ApplicationQuery = "SPEC006CHAT68QA_APP_A" },
             Row: new RagExplorerRow("SPEC006CHAT68QA_ADMIN", "SPEC006CHAT68QA_ADMIN", displayName, username,
                 "Active", "Active", null, null, "synthetic-admin-role", "synthetic-user-04", "SPEC006CHAT68QA App A")),
            (Case: "Q023-19", Intent: new RagChatIntent("query", null, "SPEC006CHAT68QA_APP_A", null)
                { RelationCode = "USER_VISIBLE_SCREENS", DirectionCode = "RIGHT_TO_LEFT", ApplicationQuery = "SPEC006CHAT68QA_APP_A" },
             Row: new RagExplorerRow("SPEC006CHAT68QA Screen", "SPEC006CHAT68QA_SCREEN", displayName, username,
                 "Active", "Active", null, null, "synthetic-screen", "synthetic-user-04", "SPEC006CHAT68QA App A"))
        };
        var projector = typeof(RagMarVirtualController).GetMethod("ProjectAnswerWithUserEmailMap", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("ProjectAnswerWithUserEmailMap was not found.");
        var render = typeof(RagMarVirtualController).GetMethod("PresentationText", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("PresentationText was not found.");
        var emails = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [username] = email };

        foreach (var testCase in cases)
        {
            var result = (RagChatPresentation)projector.Invoke(null, [testCase.Intent, new[] { testCase.Row }, emails])!;
            var responseText = (string)render.Invoke(null, [result])!;
            var selectable = result.SelectableContent?.Groups?.SingleOrDefault()
                ?? throw new Exception($"{testCase.Case} lost the structured selectable group.");
            var selectedUser = selectable.Items.SelectMany(item => item)
                .SingleOrDefault(fragment => fragment.Entity?.EntityType == RagChatEntityType.USER);
            if (result.Groups is not { Count: 1 } groups || groups[0].Items.Count != 1 ||
                groups[0].Items[0] != $"{username} ({displayName})" ||
                !responseText.Contains($"• {username} ({displayName})", StringComparison.Ordinal) ||
                responseText.Contains(email, StringComparison.Ordinal) ||
                selectedUser?.Text != $"{username} ({displayName})" || selectedUser.Entity?.EntityId == Guid.Empty ||
                selectedUser.Entity?.DisplayLabel != email || selectedUser.Entity?.InsertionText != email)
                throw new Exception($"{testCase.Case} must preserve the original answer and keep the USER shortcut email-only with its structured identity.");
        }
    }

    private static void GenericCatalogPromptsResolveCorrectly()
    {
        var cases = new[]
        {
            ("dame las compañías", "COMPANY_APPLICATION", "LEFT_TO_RIGHT", "MarVirtual"),
            ("dame las aplicaciones", "COMPANY_APPLICATION", "RIGHT_TO_LEFT", "HINEBA"),
            ("dame las pantallas", "APPLICATION_SCREEN", "RIGHT_TO_LEFT", "ConsultaCatálogo"),
            ("dame los roles", "ROLE_DESCRIPTION", "LEFT_TO_RIGHT", "ADMIN"),
            ("dame los usuarios", "APPLICATION_USER", "RIGHT_TO_LEFT", "qa.user@example.test"),
            ("dame los dispositivos", "USER_DEVICE", "RIGHT_TO_LEFT", "Terminal QA"),
            ("dame todas las aplicaciones que tenemos", "COMPANY_APPLICATION", "RIGHT_TO_LEFT", "HINEBA")
        };

        foreach (var (question, relation, direction, _) in cases)
        {
            var intent = Resolve("TryResolveEntityCatalogListingQuestion", question)
                ?? throw new Exception($"The generic catalog prompt was not resolved: {question}");
            if (intent.RelationCode != relation || intent.DirectionCode != direction || !intent.ListEntityOnly ||
                intent.CompanyQuery is not null || intent.ApplicationQuery is not null || intent.SubjectQuery is not null)
                throw new Exception($"The generic catalog prompt resolved with wrong filters or entity: {question}");
        }
    }

    private static void CompanyCodeLookupUsesGlobalCatalog()
    {
        const string code = "S007_SYNTHETIC_01";
        var resolver = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("ResolveDeterministicIntent was not found.");
        var intent = (RagChatIntent?)resolver.Invoke(null, [$"busca la compañía {code}", null]);
        if (intent is not { CatalogEntityType: RagChatEntityType.COMPANY, ListEntityOnly: true,
                RelationCode: "COMPANY_APPLICATION", DirectionCode: "LEFT_TO_RIGHT" } ||
            !string.Equals(intent.CompanyQuery, code, StringComparison.OrdinalIgnoreCase) || intent.ApplicationQuery is not null || intent.SubjectQuery is not null)
            throw new Exception("A company code lookup must resolve to the authorized global company catalog with an exact code filter.");

        var filter = typeof(RagMarVirtualController).GetMethod("FilterCatalogRows", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("FilterCatalogRows was not found.");
        var rows = new[]
        {
            new RagExplorerRow("Compañía sintética", code, null, null, "Activa", null, null, null, "company-id-1"),
            new RagExplorerRow("Otra compañía", "S007_SYNTHETIC_02", null, null, "Activa", null, null, null, "company-id-2")
        };
        var matches = (IReadOnlyList<RagExplorerRow>)filter.Invoke(null, [intent, rows])!;
        if (matches.Count != 1 || matches[0].LeftCode != code || matches[0].RightCode is not null)
            throw new Exception("The exact code lookup must return only the global catalog row, including a company with no application link.");
        var noMatch = (IReadOnlyList<RagExplorerRow>)filter.Invoke(null, [intent, new[] { rows[1] }])!;
        if (noMatch.Count != 0)
            throw new Exception("A missing exact company code must produce no catalog row rather than a relation clarification.");

        var registration = (RagChatIntent?)resolver.Invoke(null, ["Dar de alta una compañía", null]);
        if (registration?.CatalogEntityType == RagChatEntityType.COMPANY)
            throw new Exception("The read-only catalog lookup must not capture the registration command.");
    }

    private static void ApplicationNameLookupUsesGlobalCatalog()
    {
        var resolver = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("ResolveDeterministicIntent was not found.");
        var filter = typeof(RagMarVirtualController).GetMethod("FilterCatalogRows", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("FilterCatalogRows was not found.");
        var rows = new[]
        {
            new RagExplorerRow("RUTTO WEB", "RUTTO", null, null, "Activa", null, null, null, "application-rutto"),
            new RagExplorerRow("HINEBA", "HINEBA", null, null, "Activa", null, null, null, "application-hineba")
        };

        foreach (var verb in Mantarraya.Auth.Api.Services.RagChatCatalogLanguage.ListingVerbs)
        {
            var question = $"{verb} la aplicación de RUTTO WEB";
            var intent = (RagChatIntent?)resolver.Invoke(null, [question, null]);
            if (intent is not { CatalogEntityType: RagChatEntityType.APPLICATION, ListEntityOnly: true,
                    RelationCode: "COMPANY_APPLICATION", DirectionCode: "RIGHT_TO_LEFT", ApplicationQuery: not null } ||
                !string.Equals(intent.ApplicationQuery, "RUTTO WEB", StringComparison.OrdinalIgnoreCase) ||
                intent.CompanyQuery is not null || intent.SubjectQuery is not null)
                throw new Exception($"Shared verb '{verb}' did not resolve a filtered application catalog query.");

            var matches = (IReadOnlyList<RagExplorerRow>)filter.Invoke(null, [intent, rows])!;
            if (matches.Count != 1 || matches[0].LeftCode != "RUTTO")
                throw new Exception($"Shared verb '{verb}' did not filter the live application catalog by name.");
        }

        var codeLookup = (RagChatIntent?)resolver.Invoke(null, ["busca la aplicación de RUTTO", null]);
        if (codeLookup is not { CatalogEntityType: RagChatEntityType.APPLICATION, ApplicationQuery: not null, ListEntityOnly: true } ||
            !string.Equals(codeLookup.ApplicationQuery, "RUTTO", StringComparison.OrdinalIgnoreCase))
            throw new Exception("An application code must resolve to the same dynamic application catalog lookup.");
        var codeMatches = (IReadOnlyList<RagExplorerRow>)filter.Invoke(null, [codeLookup, rows])!;
        if (codeMatches.Count != 1 || codeMatches[0].LeftName != "RUTTO WEB")
            throw new Exception("An application code must return its current catalog name.");

        var companyLookup = (RagChatIntent?)resolver.Invoke(null, ["busca las aplicaciones de RUTTO", null]);
        if (companyLookup is not { RelationCode: "COMPANY_APPLICATION", DirectionCode: "LEFT_TO_RIGHT", CompanyQuery: not null } ||
            !string.Equals(companyLookup.CompanyQuery, "RUTTO", StringComparison.OrdinalIgnoreCase) || companyLookup.CatalogEntityType is not null)
            throw new Exception("The plural company-to-applications query must remain distinct from a singular application lookup.");
    }

    private static void NamedRoleScreenLookupUsesSharedVerbs()
    {
        var resolver = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("ResolveDeterministicIntent was not found.");
        foreach (var verb in Mantarraya.Auth.Api.Services.RagChatCatalogLanguage.ListingVerbs)
        {
            var intent = (RagChatIntent?)resolver.Invoke(null, [$"{verb} las pantallas del rol HINADMIN-HINEBA", null]);
            if (intent is not { RelationCode: "SCREEN_ROLE", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "HINADMIN", ApplicationQuery: "HINEBA", OutputEntityType: RagChatEntityType.SCREEN, SourceEntityType: RagChatEntityType.ROLE })
                throw new Exception($"Named role screen query failed for registered verb '{verb}': {intent?.RelationCode}/{intent?.DirectionCode}/{intent?.SubjectQuery}/{intent?.ApplicationQuery}.");
        }

        var standalone = (RagChatIntent?)resolver.Invoke(null, ["dame las pantallas del rol HINADMIN", null]);
        if (standalone is not { RelationCode: "SCREEN_ROLE", DirectionCode: "RIGHT_TO_LEFT", SubjectQuery: "HINADMIN", ApplicationQuery: null })
            throw new Exception("Standalone role name should not invent an application filter.");
    }

    private static void AccentedCompanyCodesRemainDistinct()
    {
        static RagChatIntent? ResolveCode(string code)
        {
            var resolver = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new Exception("ResolveDeterministicIntent was not found.");
            return (RagChatIntent?)resolver.Invoke(null, [$"Busca la compañía {code}", null]);
        }

        var unaccented = ResolveCode("_CA") ?? throw new Exception("Unaccented company code was not resolved.");
        var accented = ResolveCode("_CÁ") ?? throw new Exception("Accented company code was not resolved.");
        if (unaccented.CompanyQuery != "_CA" || accented.CompanyQuery != "_CÁ" ||
            string.Equals(unaccented.CompanyQuery, accented.CompanyQuery, StringComparison.OrdinalIgnoreCase))
            throw new Exception("The parser must preserve the raw code and keep CI_AS-distinct accents distinct.");

        const string unicodeCode = "ÁCME / Norte-2!";
        var unicode = ResolveCode($" {unicodeCode}  ") ?? throw new Exception("Unicode/punctuation company code was not resolved.");
        if (unicode.CompanyQuery != unicodeCode)
            throw new Exception("The parser must trim only U+0020 around the code while preserving its interior and punctuation.");

        var tooLong = ResolveCode(new string('X', 51));
        if (tooLong is not null)
            throw new Exception("A code longer than the 50 UTF-16 code-unit catalog limit must not resolve.");
    }

    private static void TypoUserFollowupKeepsApplicationFilter()
    {
        var resolver = typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("ResolveDeterministicIntent was not found.");
        var context = new RagChatContext("APPLICATION_USER", "LEFT_TO_RIGHT", "SYNTH_USER_FILTER", null,
            "APP_A", true, DateTime.UtcNow.AddMinutes(5));
        var intent = (RagChatIntent?)resolver.Invoke(null, ["busca los ususarios", context]);
        if (intent is not { RelationCode: "APPLICATION_USER", DirectionCode: "LEFT_TO_RIGHT",
                ApplicationQuery: "APP_A", ListEntityOnly: true,
                SourceEntityType: RagChatEntityType.APPLICATION, OutputEntityType: RagChatEntityType.USER } ||
            intent.SubjectQuery != "SYNTH_USER_FILTER" || intent.CompanyQuery is not null || intent.CatalogEntityType is not null)
            throw new Exception("The typo follow-up must preserve APP_A and the supported existing user filter without changing relations.");

        var buildParameters = typeof(Mantarraya.Auth.Api.Data.RagMarVirtualRepository).GetMethod("BuildExploreParameters",
            BindingFlags.NonPublic | BindingFlags.Static) ?? throw new Exception("BuildExploreParameters was not found.");
        var parameters = buildParameters.Invoke(null, [Guid.NewGuid(), Guid.NewGuid(), intent])!;
        var parameterType = parameters.GetType();
        if ((string?)parameterType.GetProperty("SubjectQuery")?.GetValue(parameters) != "SYNTH_USER_FILTER" ||
            (string?)parameterType.GetProperty("CompanyQuery")?.GetValue(parameters) is not null ||
            (string?)parameterType.GetProperty("ApplicationQuery")?.GetValue(parameters) != "APP_A")
            throw new Exception("The repository parameters must retain the context user filter and APP_A and must not introduce a company filter.");

        var row = new RagExplorerRow("APP_A", "APP_A", "Usuario sintético", "SYNTH_USER_FILTER",
            "Activa", "Activa", null, null, "app-a", "user-a");
        var presentation = Project(intent, row);
        if (presentation.Kind != "results" || presentation.Heading != "Usuarios disponibles" ||
            presentation.Items is not { Count: 1 } items ||
            !items[0].Contains("SYNTH_USER_FILTER", StringComparison.Ordinal) ||
            presentation.SelectableContent?.Items is not { Count: 1 })
            throw new Exception("The contextual follow-up must project only the supplied synthetic APP_A result row as a selectable user.");

        var expired = context with { ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1) };
        var expiredIntent = (RagChatIntent?)resolver.Invoke(null, ["busca los ususarios", expired]);
        if (expiredIntent is not { NeedsClarification: true, CatalogEntityType: null, ApplicationQuery: null })
            throw new Exception("An expired application context must fail closed with clarification, not a global user listing.");

        var unsupportedCompanyFilter = context with { CompanyQuery = "SYNTH_COMPANY_FILTER" };
        var blocked = (RagChatIntent?)resolver.Invoke(null, ["busca los ususarios", unsupportedCompanyFilter]);
        if (blocked is not { NeedsClarification: true, CatalogEntityType: null, ApplicationQuery: null })
            throw new Exception("A contextual company filter unsupported by APPLICATION_USER must fail closed, not broaden the query.");

        var noContext = (RagChatIntent?)resolver.Invoke(null, ["busca los ususarios", null]);
        if (noContext is not { NeedsClarification: true, CatalogEntityType: null, ApplicationQuery: null } ||
            Resolve("TryResolveEntityCatalogListingQuestion", "busca los ususarios") is not null)
            throw new Exception("The typo phrase without a live application context must not become a global catalog listing.");
    }

    private static void FilteredCatalogPromptsRemainSpecific()
    {
        foreach (var question in new[] { "dame las aplicaciones de HINEBA", "dame los usuarios de HINEBA", "dame los roles de TURNNO" })
        {
            if (Resolve("TryResolveEntityCatalogListingQuestion", question) is not null)
                throw new Exception($"A filtered/specific prompt was captured by generic listing: {question}");
        }
    }

    private static void UsersByRolePreserveBothFilters()
    {
        var question = "que usuarios tienen el rol FARO_ADMIN de HINEBA";
        var intent = Resolve("TryResolveUsersForRoleQuestion", question)
            ?? throw new Exception("Users-by-role prompt was not resolved.");
        var normalized = typeof(RagMarVirtualController).GetMethod("NormalizeRoleUserLookup", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [question, intent]) as RagChatIntent;
        if (normalized is null || normalized.RelationCode != "ROLE_USER" || normalized.DirectionCode != "LEFT_TO_RIGHT" ||
            normalized.SubjectQuery != "FARO_ADMIN" || normalized.ApplicationQuery != "HINEBA")
            throw new Exception("The role and explicit application filters were not preserved.");
    }

    private static void RoleLabelsResolveBothParts()
    {
        var question = "que usuarios tiene el rol FARO_ADMIN-ELFARO";
        var intent = Resolve("TryResolveUsersForRoleQuestion", question)
            ?? throw new Exception("Users-by-composite-role prompt was not resolved.");
        if (intent.SubjectQuery != "FARO_ADMIN" || intent.ApplicationQuery != "ELFARO" || intent.DirectionCode != "LEFT_TO_RIGHT")
            throw new Exception("The composite role label was not split into role and application.");

        var explicitApplication = Resolve("TryResolveUsersForRoleQuestion", "que usuarios tiene el rol FARO_ADMIN-ELFARO de HINEBA")
            ?? throw new Exception("The explicit application override was not resolved.");
        if (explicitApplication.SubjectQuery != "FARO_ADMIN" || explicitApplication.ApplicationQuery != "HINEBA")
            throw new Exception("The explicit application did not override the application suffix from the role label.");
    }

    private static void RolesByEmailResolveDeterministically()
    {
        foreach (var verb in Mantarraya.Auth.Api.Services.RagChatCatalogLanguage.ListingVerbs)
        {
            var question = $"{verb} los roles de vladyhm@gmail.com";
            var intent = ResolveDeterministic(question)
                ?? throw new Exception($"Role-by-email prompt was not resolved: {question}");
            if (intent.RelationCode != "ROLE_USER" || intent.DirectionCode != "RIGHT_TO_LEFT" ||
                intent.SubjectQuery != "vladyhm@gmail.com" || intent.ApplicationQuery is not null ||
                intent.SourceEntityType != RagChatEntityType.USER)
                throw new Exception($"Role-by-email prompt has incorrect subject/application: {question}");
        }

        var applicationCatalog = Resolve("TryResolveRoleCatalogQuestion", "dame los roles de la aplicación RUTTO WEB")
            ?? throw new Exception("Application role catalog prompt was not resolved.");
        if (applicationCatalog.RelationCode != "ROLE_DESCRIPTION" ||
            !string.Equals(applicationCatalog.ApplicationQuery, "RUTTO WEB", StringComparison.OrdinalIgnoreCase))
            throw new Exception("Application role catalog listing must continue resolving an application name rather than a user.");
        if (Resolve("TryResolveRoleCatalogQuestion", "dame los roles de vladyhm@gmail.com") is not null)
            throw new Exception("An email must not be accepted as an application role catalog filter.");

        var filtered = Resolve("TryResolveUserRoleListingQuestion", "dame los roles de vladyhm@gmail.com en REVANNCHA")
            ?? throw new Exception("Filtered role-by-email prompt was not resolved.");
        if (filtered.SubjectQuery != "vladyhm@gmail.com" || filtered.ApplicationQuery != "REVANNCHA")
            throw new Exception("The explicit application filter for role-by-email was lost.");
    }
    private static void ApplicationReferencesAreStructured()
    {
        var response = Project(
            new RagChatIntent("query", null, null, null)
            {
                RelationCode = "COMPANY_APPLICATION",
                DirectionCode = "RIGHT_TO_LEFT",
                ListEntityOnly = true
            },
            new RagExplorerRow("HINEBA", "HINEBA", "MarVirtual", "MV", "Activa", "Activa", null, null, "app-1", "company-1"));

        var item = response.SelectableContent?.Items?.Single().Single();
        if (item?.Entity is not { EntityType: RagChatEntityType.APPLICATION } reference ||
            reference.EntityId == Guid.Empty || reference.DisplayLabel != "HINEBA" || reference.InsertionText != "HINEBA")
            throw new Exception("The application list item did not include its typed structured reference.");
        if (response.Items?.Single() != reference.DisplayLabel)
            throw new Exception("The legacy item label diverged from the selectable item label.");
    }

    private static void HomonymsStayDistinct()
    {
        var response = Project(
            new RagChatIntent("query", null, null, null)
            {
                RelationCode = "COMPANY_APPLICATION",
                DirectionCode = "RIGHT_TO_LEFT",
                ListEntityOnly = true
            },
            new RagExplorerRow("HINEBA", "HINEBA", "MarVirtual", "MV", "Activa", "Activa", null, null, "app-1", "company-1"),
            new RagExplorerRow("HINEBA", "HINEBA", "MarVirtual", "MV", "Activa", "Activa", null, null, "app-2", "company-2"));

        var items = response.SelectableContent?.Items?.Select(fragments => fragments.Single()).ToArray();
        if (items is not { Length: 2 } || items[0].Entity?.EntityId == items[1].Entity?.EntityId ||
            items[0].Text == items[1].Text || items.Any(item => item.Entity?.DisplayLabel != item.Text))
            throw new Exception("Homonymous applications must retain distinct IDs and visible labels.");
    }

    private static void AllSixEntityTypesAreMapped()
    {
        var cases = new[]
        {
            ("COMPANY_APPLICATION", "LEFT_TO_RIGHT", RagChatEntityType.COMPANY, "MarVirtual", "company-1"),
            ("COMPANY_APPLICATION", "RIGHT_TO_LEFT", RagChatEntityType.APPLICATION, "HINEBA", "application-1"),
            ("APPLICATION_SCREEN", "LEFT_TO_RIGHT", RagChatEntityType.APPLICATION, "HINEBA", "application-1"),
            ("APPLICATION_SCREEN", "RIGHT_TO_LEFT", RagChatEntityType.SCREEN, "ConsultaCatálogo", "screen-1"),
            ("SCREEN_ROLE", "LEFT_TO_RIGHT", RagChatEntityType.SCREEN, "ConsultaCatálogo", "screen-1"),
            ("SCREEN_ROLE", "RIGHT_TO_LEFT", RagChatEntityType.ROLE, "Operador", "role-1"),
            ("ROLE_USER", "LEFT_TO_RIGHT", RagChatEntityType.ROLE, "Operador", "role-1"),
            ("ROLE_USER", "RIGHT_TO_LEFT", RagChatEntityType.USER, "QA User", "user-1"),
            ("APPLICATION_USER", "LEFT_TO_RIGHT", RagChatEntityType.USER, "QA User", "user-1"),
            ("APPLICATION_USER", "RIGHT_TO_LEFT", RagChatEntityType.USER, "QA User", "user-1"),
            ("USER_DEVICE", "LEFT_TO_RIGHT", RagChatEntityType.USER, "QA User", "user-1"),
            ("USER_DEVICE", "RIGHT_TO_LEFT", RagChatEntityType.DEVICE, "Terminal QA", "device-1")
        };

        foreach (var (relation, direction, expectedType, label, identity) in cases)
        {
            var intent = new RagChatIntent("query", null, null, null)
            {
                RelationCode = relation,
                DirectionCode = direction,
                ListEntityOnly = true
            };
            var row = relation == "APPLICATION_USER" && direction == "LEFT_TO_RIGHT"
                ? new RagExplorerRow("HINEBA", "HINEBA", label, label, "Activa", "Activa", null, null,
                    "application-1", identity, "HINEBA")
                : new RagExplorerRow(label, label, "Conector", "CONNECTOR", "Activa", "Activa", null,
                    null, identity, "connector-1", "HINEBA");
            var response = Project(intent, row);
            var reference = response.SelectableContent?.Items?.Single().Single().Entity;
            if (reference is null || reference.EntityType != expectedType || reference.EntityId == Guid.Empty)
                throw new Exception($"{relation}/{direction} did not project the expected {expectedType} reference.");
        }
    }

    private static void GlobalUserCatalogUsesEmailOnlyReferences()
    {
        var project = typeof(RagMarVirtualController).GetMethod("ProjectAnswerWithUserEmailMap", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("ProjectAnswerWithUserEmailMap was not found.");
        var intent = new RagChatIntent("query", null, null, null)
        {
            RelationCode = "APPLICATION_USER",
            DirectionCode = "RIGHT_TO_LEFT",
            CatalogEntityType = RagChatEntityType.USER,
            ListEntityOnly = true
        };
        const string userName = "SPEC006CHAT68QA_USER";
        const string expectedEmail = "qa.chat68.user04@example.test";
        var row = new RagExplorerRow("Synthetic User", userName, null, null, "Active", null,
            null, null, "synthetic-user-04", null, "HINEBA");
        var emailMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [userName] = expectedEmail
        };

        var response = (RagChatPresentation)project.Invoke(null, [intent, new[] { row }, emailMap])!;
        var fragments = response.SelectableContent?.Items?.Single()
            ?? throw new Exception("The global USER catalog did not return a selectable item.");
        var reference = fragments.Single().Entity
            ?? throw new Exception("The global USER catalog did not preserve a structured USER reference.");
        if (response.Items is not [var visible] || visible != $"{userName} (Synthetic User)" ||
            fragments.Single().Text != $"{userName} (Synthetic User)" ||
            reference.EntityType != RagChatEntityType.USER || reference.EntityId == Guid.Empty ||
            reference.DisplayLabel != expectedEmail || reference.InsertionText != expectedEmail ||
            reference.DisplayLabel.Contains(userName, StringComparison.OrdinalIgnoreCase) ||
            reference.InsertionText.Contains(userName, StringComparison.OrdinalIgnoreCase))
            throw new Exception("Global USER catalog rows must appear once with full visible identity and email-only selection metadata.");

        var missingEmail = (RagChatPresentation)project.Invoke(null, [intent, new[] { row },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)])!;
        var missingReference = missingEmail.SelectableContent?.Items?.Single().Single().Entity;
        if (missingReference is not null || missingEmail.Items is not [var missingVisible] ||
            missingVisible != $"{userName} (Synthetic User)")
            throw new Exception("A USER without email must not fall back to a username/name selectable reference.");
    }

    private static void ResolvedRoleIntentsProjectCorrectly()
    {
        var usersByRole = Resolve("TryResolveUsersForRoleQuestion", "que usuarios tienen el rol FARO_ADMIN de HINEBA")!;
        var userRows = Project(usersByRole,
            new RagExplorerRow("FARO_ADMIN", "FARO_ADMIN", "QA User", "qa.user@example.test", "Activa", "Activa",
                "Administrador QA", null, "role-1", "user-1", "HINEBA"));
        var userJson = JsonSerializer.Serialize(userRows);
        if (!userJson.Contains("qa.user@example.test", StringComparison.Ordinal) ||
            !userJson.Contains("FARO_ADMIN", StringComparison.Ordinal))
            throw new Exception("The role-to-user result projection did not show its matching user and role.");

        var rolesByUser = Resolve("TryResolveUserRoleListingQuestion", "dame los roles de qa.user@example.test")!;
        var roleRows = Project(rolesByUser,
            new RagExplorerRow("QA User", "qa.user@example.test", "ADMIN", "ADMIN", "Activa", "Activa",
                "Administrador TURNNO", null, "user-1", "role-2", "TURNNO"),
            new RagExplorerRow("QA User", "qa.user@example.test", "FARO_ADMIN", "FARO_ADMIN", "Activa", "Activa",
                "Administración Faro", null, "user-1", "role-3", "ELFARO"));
        var roleJson = JsonSerializer.Serialize(roleRows);
        if (!roleJson.Contains("TURNNO", StringComparison.Ordinal) || !roleJson.Contains("ELFARO", StringComparison.Ordinal) ||
            !roleJson.Contains("ADMIN", StringComparison.Ordinal) || !roleJson.Contains("FARO_ADMIN", StringComparison.Ordinal))
            throw new Exception("Role lookup by email did not project role assignments by application.");
    }
    private static void RoleUserHeaderAndRoleAreSelectable()
    {
        var response = Project(
            new RagChatIntent("query", null, "qa.user@example.test", null)
            {
                RelationCode = "ROLE_USER",
                DirectionCode = "RIGHT_TO_LEFT"
            },
            new RagExplorerRow("QA User", "qa.user@example.test", "ADMIN", "ADMIN", "Activa", "Activa", "Administrador", null, "user-1", "role-1", "TURNNO"));

        var group = response.SelectableContent?.Groups?.Single()
            ?? throw new Exception("The role-user grouped result was not projected.");
        var heading = group.Heading.Single();
        var role = group.Items.Single().Single();
        if (heading.Entity is not { EntityType: RagChatEntityType.USER, DisplayLabel: "qa.user@example.test (QA User) · TURNNO", InsertionText: "qa.user@example.test (QA User) · TURNNO" } ||
            role.Entity is not { EntityType: RagChatEntityType.ROLE, DisplayLabel: "ADMIN-TURNNO", InsertionText: "ADMIN-TURNNO" })
            throw new Exception("The user heading and role must each expose their own selectable entity reference.");
    }

    private static void ScreenRoleInverseKeepsBothReferences()
    {
        var response = Project(
            new RagChatIntent("query", null, "SPEC006CHAT68QA_ADMIN", null)
            {
                RelationCode = "SCREEN_ROLE",
                DirectionCode = "RIGHT_TO_LEFT",
                ApplicationQuery = "TURNNO"
            },
            new RagExplorerRow("SPEC006CHAT68QA synthetic admin", "SPEC006CHAT68QA_ADMIN", "SPEC006CHAT68QA Screen TURNNO",
                "SPEC006CHAT68QA_SCREEN", "Definido", "Activa", "TURNNO", null, "synthetic-role-47", "synthetic-screen-47", "TURNNO"));

        var group = response.SelectableContent?.Groups?.Single()
            ?? throw new Exception("The inverse screen-role result must contain a selectable group header.");
        var headingReference = group.Heading.Single().Entity;
        var screenReference = group.Items.Single().Single().Entity;
        if (headingReference is not { EntityType: RagChatEntityType.ROLE } ||
            screenReference is not { EntityType: RagChatEntityType.SCREEN } ||
            headingReference.EntityId == Guid.Empty || screenReference.EntityId == Guid.Empty || headingReference.EntityId == screenReference.EntityId)
            throw new Exception($"SCREEN_ROLE/RIGHT_TO_LEFT refs mismatch: headingRole={headingReference?.EntityType == RagChatEntityType.ROLE}; itemScreen={screenReference?.EntityType == RagChatEntityType.SCREEN}; headingHasId={headingReference?.EntityId != Guid.Empty}; itemHasId={screenReference?.EntityId != Guid.Empty}; distinctIds={headingReference?.EntityId != screenReference?.EntityId}.");
    }

    private static void SourceIdentifiersAreNotExposed()
    {
        const string devicePk = "DATABASE_DEVICE_PK_SENTINEL";
        const string userPk = "DATABASE_USER_PK_SENTINEL";
        const string installationId = "DEVICE_INSTALLATION_ID_SENTINEL";
        var sensitiveFields = new[] { "PushToken", "InstallationId", "PasswordHash", "PasswordSalt" };
        var response = Project(
            new RagChatIntent("query", null, null, null)
            {
                RelationCode = "USER_DEVICE",
                DirectionCode = "RIGHT_TO_LEFT",
                ListEntityOnly = true
            },
            new RagExplorerRow("Terminal QA", installationId, "QA User", "qa.user", "Activa", "Activa",
                "AppVersion 1.0", DateTime.UnixEpoch, devicePk, userPk, "HINEBA"));

        var json = JsonSerializer.Serialize(response);
        var reference = response.SelectableContent?.Items?.Single().Single().Entity;
        var visibleLabel = response.Items?.Single();
        if (reference is not { EntityType: RagChatEntityType.DEVICE } || reference.EntityId == Guid.Empty ||
            reference.EntityId.ToString() == devicePk || reference.DisplayLabel != visibleLabel ||
            reference.InsertionText != visibleLabel ||
            new[] { devicePk, userPk, installationId }.Any(value => json.Contains(value, StringComparison.Ordinal)) ||
            sensitiveFields.Any(value => json.Contains(value, StringComparison.Ordinal)))
            throw new Exception("Selectable metadata exposed source identifiers or a sensitive device value.");
    }

    private static void DeviceVersionTextIsRepairedInApiPresentation()
    {
        const string prefix = "Registro activo · ";
        const string suffix = " registrada SPEC006QA-SYNTHETIC";
        const string mojibakeDetail = prefix + "VersiÃ³n" + suffix;
        const string expectedDetail = prefix + "Versión" + suffix;
        var normalize = typeof(RagMarVirtualController).GetMethod("NormalizeDeviceDetailEncoding", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("NormalizeDeviceDetailEncoding was not found.");
        var directlyNormalized = (string)normalize.Invoke(null, [mojibakeDetail])!;
        var normalizedAgain = (string)normalize.Invoke(null, [directlyNormalized])!;
        var intent = new RagChatIntent("query", null, null, null)
        {
            RelationCode = "USER_DEVICE",
            DirectionCode = "RIGHT_TO_LEFT",
            ListEntityOnly = true
        };

        var repaired = Project(intent,
            new RagExplorerRow("Terminal sintético", "DEVICE-SYNTHETIC", "USER-SYNTHETIC", "USER-SYNTHETIC",
                "Active", "Active", mojibakeDetail, null, "device-synthetic", "user-synthetic", "HINEBA"));
        var correctUtf8 = Project(intent,
            new RagExplorerRow("Terminal sintético", "DEVICE-SYNTHETIC", "USER-SYNTHETIC", "USER-SYNTHETIC",
                "Active", "Active", expectedDetail, null, "device-synthetic", "user-synthetic", "HINEBA"));

        var textMethod = typeof(RagMarVirtualController).GetMethod("PresentationText", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Exception("PresentationText was not found.");
        var answer = (string)textMethod.Invoke(null, [repaired])!;
        var expectedAnswer = $"Dispositivos disponibles{Environment.NewLine}• Terminal sintético · {expectedDetail}{Environment.NewLine}¿De cuál quieres consultar usuarios?";
        var apiResponse = new RagChatResponse(Guid.NewGuid(), "USER_DEVICE", answer, [], [], false, repaired);
        var apiJson = JsonSerializer.Serialize(apiResponse);
        var reopened = JsonSerializer.Deserialize<RagChatResponse>(apiJson)
            ?? throw new Exception("Synthetic DEVICE response JSON did not deserialize.");
        var correctAnswer = (string)textMethod.Invoke(null, [correctUtf8])!;

        if (directlyNormalized != expectedDetail || normalizedAgain != expectedDetail ||
            repaired.Items is not [var repairedItem] || repairedItem != $"Terminal sintético · {expectedDetail}" ||
            answer != expectedAnswer || reopened.Answer != expectedAnswer ||
            correctAnswer != expectedAnswer || reopened.Answer.Contains("VersiÃ³n", StringComparison.Ordinal))
            throw new Exception($"DEVICE encoding projection mismatch: normalized={directlyNormalized}; inputCodes={string.Join(',', mojibakeDetail.Select(character => ((int)character).ToString("X4")))}; outputCodes={string.Join(',', directlyNormalized.Select(character => ((int)character).ToString("X4")))}; idempotent={normalizedAgain == expectedDetail}; item={string.Join("|", repaired.Items ?? [])}; answer={answer.Replace(Environment.NewLine, "|")}; valid={correctAnswer.Replace(Environment.NewLine, "|")}.");
    }

    private static void LegacyResponsesRemainValid()
    {
        var response = Project(new RagChatIntent("query", null, null, null)
            { RelationCode = "UNSUPPORTED", DirectionCode = "LEFT_TO_RIGHT" },
            new RagExplorerRow("Entidad", "E", "Dato", "D", "Activa", "Activa", null, null, "id-1", "id-2"));

        if (response.SelectionVersion is not null || response.SelectableContent is not null || response.Groups is null)
            throw new Exception("Unsupported projection responses must retain their original presentation only.");
    }

    private static void SelectableMetadataRoundTrips()
    {
        var before = Project(
            new RagChatIntent("query", null, null, null)
            {
                RelationCode = "COMPANY_APPLICATION",
                DirectionCode = "RIGHT_TO_LEFT",
                ListEntityOnly = true
            },
            new RagExplorerRow("HINEBA", "HINEBA", "MarVirtual", "MV", "Activa", "Activa", null, null, "app-1", "company-1"));

        // RagMarVirtualRepository persists with JsonSerializer.Serialize and reopens with Deserialize.
        var presentationJson = JsonSerializer.Serialize(before);
        var after = JsonSerializer.Deserialize<RagChatPresentation>(presentationJson)
            ?? throw new Exception("Selectable presentation did not deserialize.");
        var beforeReference = before.SelectableContent?.Items?.Single().Single().Entity;
        var afterReference = after.SelectableContent?.Items?.Single().Single().Entity;
        if (after.SelectionVersion != 1 || beforeReference is null || afterReference is null ||
            afterReference.EntityType != beforeReference.EntityType ||
            afterReference.EntityId != beforeReference.EntityId ||
            afterReference.DisplayLabel != beforeReference.DisplayLabel ||
            afterReference.InsertionText != beforeReference.InsertionText)
            throw new Exception("Selectable metadata changed while serialized and reopened from history JSON.");
    }

    private static void LegacyHistoryRoundTrips()
    {
        var before = new RagChatPresentation("results", "Usuarios por aplicación",
            [new RagPresentationGroup("HINEBA", ["qa.one@example.test"])]);
        var presentationJson = JsonSerializer.Serialize(before);
        var after = JsonSerializer.Deserialize<RagChatPresentation>(presentationJson)
            ?? throw new Exception("Legacy presentation did not deserialize.");
        if (after.SelectionVersion is not null || after.SelectableContent is not null ||
            after.Heading != before.Heading || after.Groups?.Single().Items.Single() != "qa.one@example.test" ||
            presentationJson.Contains("SelectionVersion", StringComparison.Ordinal) ||
            presentationJson.Contains("SelectableContent", StringComparison.Ordinal))
            throw new Exception("Legacy history must reopen without selection metadata or altered strings.");
    }
}
