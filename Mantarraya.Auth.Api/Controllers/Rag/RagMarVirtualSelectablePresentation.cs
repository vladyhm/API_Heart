using Mantarraya.Auth.Api.Models.RagMarVirtual;

namespace Mantarraya.Auth.Api.Controllers.Rag;

public sealed partial class RagMarVirtualController
{
    private static RagChatPresentation BuildHomonymClarificationPresentation(
        RagChatIntent intent,
        IReadOnlyList<RagExplorerRow> rows,
        IReadOnlyDictionary<string, string>? emailByUserName = null)
    {
        // Match the stable Chat_ExploreAccess row contract. The USER side depends on relation direction; selection metadata keeps its structured identity.
        var userOnRight = IsUserOnRight(intent);
        var users = rows
            .Select(row => new
            {
                Name = userOnRight ? row.RightName : row.LeftName,
                UserName = userOnRight ? row.RightCode : row.LeftCode,
                Identity = userOnRight ? row.RightIdentity : row.LeftIdentity
            })
            .Where(user => !string.IsNullOrWhiteSpace(user.UserName))
            .DistinctBy(user => user.UserName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        // User choices are writing shortcuts: expose only the account email.
        // If a valid email is unavailable, do not leak username/name as a substitute.
        var emailOnly = emailByUserName is not null && users.All(user =>
            emailByUserName.TryGetValue(user.UserName!, out var email) && IsValidSelectableEmail(email));
        if (emailByUserName is not null && !emailOnly)
            return new RagChatPresentation("clarification", "No pude mostrar opciones de cuenta porque falta un correo válido.");
        var labels = users.Select(user => emailOnly
            ? emailByUserName![user.UserName!]
            : string.IsNullOrWhiteSpace(user.Name) || user.Name!.Equals(user.UserName, StringComparison.OrdinalIgnoreCase)
                ? user.UserName!
                : $"{user.UserName} ({user.Name})").ToArray();
        var candidateRows = users.Select(user => new RagExplorerRow(
            user.Name, user.UserName, null, null, "Activa", null, null, null, user.Identity)).ToArray();
        var presentation = new RagChatPresentation("clarification", AccountClarificationHeading, Items: labels);

        // Keep the structured username and identity in the candidate row so
        // selection metadata remains stable; only visible/insertion text uses email.
        if (candidateRows.Length < 2 || candidateRows.Any(user => string.IsNullOrWhiteSpace(user.LeftCode)))
            return presentation;

        var selectableIntent = new RagChatIntent("query", null, null, null)
        {
            RelationCode = "APPLICATION_USER",
            DirectionCode = "RIGHT_TO_LEFT",
            ListEntityOnly = true
        };
        var selectable = AddSelectableContent(presentation, selectableIntent, candidateRows);
        if (selectable.SelectableContent?.Items is not { } selectableItems)
            return selectable;

        // Keep both visible label and inserted text to the email only.
        var items = selectableItems.Select((fragments, index) =>
        {
            var selectionText = emailOnly ? emailByUserName![users[index].UserName!] : users[index].UserName!;
            return (IReadOnlyList<RagChatTextFragment>)fragments.Select(fragment =>
                fragment.Entity is { EntityType: RagChatEntityType.USER } reference
                    ? fragment with { Entity = reference with { DisplayLabel = selectionText, InsertionText = selectionText }, Text = selectionText }
                    : fragment).ToArray();
        }).ToArray();
        return selectable with
        {
            Items = labels,
            SelectableContent = selectable.SelectableContent with { Items = items }
        };
    }

    private static bool IsUserOnRight(RagChatIntent intent) => intent.RelationCode switch
    {
        "ROLE_USER" or "APPLICATION_USER" => intent.DirectionCode == "LEFT_TO_RIGHT",
        "USER_DEVICE" or "USER_VISIBLE_SCREENS" => intent.DirectionCode == "RIGHT_TO_LEFT",
        _ => false
    };

    private static bool IsValidSelectableEmail(string email) =>
        email.Length <= 254 && System.Text.RegularExpressions.Regex.IsMatch(email,
            @"^[^\s@<>]+@[^\s@<>]+\.[^\s@<>]+$",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private static RagChatPresentation AddSelectableContent(
        RagChatPresentation presentation,
        RagChatIntent intent,
        IReadOnlyList<RagExplorerRow> rows)
        => AddSelectableContentWithUserEmails(presentation, intent, rows, null);

    private static RagChatPresentation AddSelectableContentWithUserEmails(
        RagChatPresentation presentation,
        RagChatIntent intent,
        IReadOnlyList<RagExplorerRow> rows,
        IReadOnlyDictionary<string, string>? userEmailByName)
    {
        if (EntityTypeFor(intent, useLeft: false) is null && EntityTypeFor(intent, useLeft: true) is null)
            return presentation;

        var identifiers = new Dictionary<(RagChatEntityType Type, string Scope, string Identity), Guid>();
        var heading = PlainText(presentation.Heading);

        if (intent.ListEntityOnly)
        {
            var listOnRight = intent.RelationCode == "APPLICATION_USER" && intent.DirectionCode == "LEFT_TO_RIGHT";
            var useLeft = !listOnRight;
            var entityType = EntityTypeFor(intent, useLeft);
            if (entityType is null || presentation.Items is null)
                return presentation;

            var entityName = intent.CatalogEntityType is { } catalogType
                ? Mantarraya.Auth.Api.Services.RagChatCatalogLanguage.For(catalogType).Name
                : EntityName(intent.RelationCode, intent.DirectionCode, right: !useLeft);
            var entities = rows.DistinctBy(row => useLeft
                ? EntityKey(row.LeftIdentity, row.LeftCode, row.LeftName)
                : EntityKey(row.RightIdentity, row.RightCode, row.RightName)).ToArray();
            if (entities.Length != presentation.Items.Count)
                return presentation;
            var visibleItemsByIdentity = ProjectItemLabelsByIdentity(entities, intent, entityName, useLeft);

            var drafts = new List<SelectableLabelDraft>();
            foreach (var row in entities)
            {
                var itemType = entityType;
                var visibleText = visibleItemsByIdentity[EntityKey(
                    useLeft ? row.LeftIdentity : row.RightIdentity,
                    useLeft ? row.LeftCode : row.RightCode,
                    useLeft ? row.LeftName : row.RightName)];
                var label = visibleText;
                if (entityType == RagChatEntityType.USER && userEmailByName is not null)
                {
                    var userCode = useLeft ? row.LeftCode : row.RightCode;
                    if (string.IsNullOrWhiteSpace(userCode) ||
                        !userEmailByName.TryGetValue(userCode, out var email) || !IsValidSelectableEmail(email))
                    {
                        itemType = null;
                        label = string.Empty;
                    }
                    else
                    {
                        label = email.Trim();
                    }
                }
                drafts.Add(CreateDraft(drafts.Count, -1, row, useLeft, itemType, label, intent, visibleText));
            }
            Disambiguate(drafts);

            var orderedDrafts = drafts.OrderBy(draft => draft.GroupIndex).ToArray();
            var selectable = new RagChatSelectableContent(
                heading,
                Items: orderedDrafts.Select(draft =>
                    (IReadOnlyList<RagChatTextFragment>)EntityText(draft.VisibleText, CreateReference(draft, identifiers))).ToArray(),
                Suggestion: presentation.Suggestion);

            return presentation with
            {
                Items = orderedDrafts.Select(draft => draft.VisibleText).ToArray(),
                SelectionVersion = 1,
                SelectableContent = selectable
            };
        }

        var leftType = EntityTypeFor(intent, useLeft: true);
        var rightType = EntityTypeFor(intent, useLeft: false);
        var specialGrouping = intent.RelationCode is "ROLE_DESCRIPTION" or "USER_EMAIL" or "USER_PHONE";
        var rowGroups = specialGrouping
            ? rows.GroupBy(row => $"{EntityKey(row.LeftIdentity, row.LeftCode, row.LeftName)}\u001f", StringComparer.OrdinalIgnoreCase).ToArray()
            : rows.GroupBy(row => $"{EntityKey(row.LeftIdentity, row.LeftCode, row.LeftName)}\u001f{(intent.RelationCode == "COMPANY_APPLICATION_USER" || intent.RelationCode is "COMPANY_SCREEN" or "COMPANY_ROLE" ? ExtractApplicationFromDetail(row.Detail) ?? row.Detail : row.AppName is null ? string.Empty : row.Detail)}", StringComparer.OrdinalIgnoreCase).ToArray();

        if (presentation.Groups is null || presentation.Groups.Count != rowGroups.Length)
            return presentation;

        var groupDrafts = new List<SelectableLabelDraft>();
        var itemDrafts = new List<SelectableLabelDraft>();
        for (var groupIndex = 0; groupIndex < rowGroups.Length; groupIndex++)
        {
            var group = rowGroups[groupIndex].ToArray();
            var legacyGroup = presentation.Groups[groupIndex];
            if (group.Length == 0) return presentation;

            groupDrafts.Add(CreateDraft(groupIndex, -1, group[0], useLeft: true, leftType,
                legacyGroup.Heading, intent, visibleText: legacyGroup.Heading));

            if (rightType is null) continue;
            var distinct = group.DistinctBy(row => EntityKey(row.RightIdentity, row.RightCode, row.RightName)).ToArray();
            var labelsByIdentity = ProjectItemLabelsByIdentity(distinct, intent,
                EntityName(intent.RelationCode, intent.DirectionCode, true));

            for (var itemIndex = 0; itemIndex < distinct.Length; itemIndex++)
            {
                var row = distinct[itemIndex];
                var referenceType = rightType;
                var rowIdentity = EntityKey(row.RightIdentity, row.RightCode, row.RightName);
                if (!labelsByIdentity.TryGetValue(rowIdentity, out var visibleText)) return presentation;
                var referenceLabel = visibleText;
                if (rightType == RagChatEntityType.USER && userEmailByName is not null &&
                    HasSelectableEmail(row.RightCode, userEmailByName))
                {
                    referenceLabel = UserEmailLabel(row.RightCode, userEmailByName);
                }
                else if (rightType == RagChatEntityType.USER && userEmailByName is not null)
                {
                    referenceType = null;
                    referenceLabel = string.Empty;
                }
                itemDrafts.Add(CreateDraft(groupIndex, itemIndex, row, useLeft: false,
                    referenceType, referenceLabel, intent, visibleText));
            }
        }

        Disambiguate(groupDrafts);
        Disambiguate(itemDrafts);
        var projectedGroups = new RagPresentationGroup[presentation.Groups.Count];
        var selectableGroups = new RagChatSelectableGroup[presentation.Groups.Count];

        for (var groupIndex = 0; groupIndex < presentation.Groups.Count; groupIndex++)
        {
            var legacyGroup = presentation.Groups[groupIndex];
            var groupHeading = groupDrafts.Single(draft => draft.GroupIndex == groupIndex);
            var projectedItems = itemDrafts.Where(draft => draft.GroupIndex == groupIndex)
                .OrderBy(draft => draft.ItemIndex).ToArray();
            var hasSelectableGroupIdentity = leftType != RagChatEntityType.USER || userEmailByName is null ||
                HasSelectableEmail(groupHeading.Row.LeftCode, userEmailByName);
            var groupReference = leftType is null || !hasSelectableGroupIdentity
                ? null
                : CreateReference(groupHeading, identifiers);
            if (groupReference is { EntityType: RagChatEntityType.USER } &&
                userEmailByName is not null &&
                userEmailByName.TryGetValue(groupHeading.Row.LeftCode ?? string.Empty, out var groupEmail) &&
                IsValidSelectableEmail(groupEmail))
            {
                // The answer keeps its original visible heading. Only the structured
                // USER shortcut uses the canonical email for display/insertion.
                groupReference = groupReference with
                {
                    DisplayLabel = groupEmail.Trim(),
                    InsertionText = groupEmail.Trim()
                };
            }
            var selectableItems = projectedItems.Select(draft =>
                (IReadOnlyList<RagChatTextFragment>)EntityText(draft.VisibleText, CreateReference(draft, identifiers))).ToArray();
            var common = legacyGroup.CommonAttributes is null ? null : PlainText(legacyGroup.CommonAttributes);

            projectedGroups[groupIndex] = legacyGroup with
            {
                Heading = groupHeading.Label,
                // Keep the answer text exactly as projected by the query. A
                // validated email is only the selectable USER shortcut; it must
                // not replace the visible response item (Q-011).
                Items = projectedItems.Select(draft => draft.VisibleText).ToArray()
            };
            selectableGroups[groupIndex] = new RagChatSelectableGroup(
                EntityText(groupHeading.Label, groupReference),
                selectableItems,
                common);
        }

        return presentation with
        {
            Groups = projectedGroups,
            SelectionVersion = 1,
            SelectableContent = new RagChatSelectableContent(
                heading,
                Groups: selectableGroups,
                Suggestion: presentation.Suggestion)
        };
    }

    private sealed class SelectableLabelDraft
    {
        public required int GroupIndex { get; init; }
        public required int ItemIndex { get; init; }
        public required RagExplorerRow Row { get; init; }
        public required bool UseLeft { get; init; }
        public required RagChatEntityType? EntityType { get; init; }
        public required string BaseLabel { get; init; }
        public required string Identity { get; init; }
        public required string Scope { get; init; }
        public required string IdentityScope { get; init; }
        public required string IdentityKey { get; init; }
        public required string Label { get; set; }
        public required string VisibleText { get; set; }
        public required string ReferenceLabel { get; init; }
    }

    private static SelectableLabelDraft CreateDraft(
        int groupIndex,
        int itemIndex,
        RagExplorerRow row,
        bool useLeft,
        RagChatEntityType? entityType,
        string label,
        RagChatIntent intent,
        string? visibleText = null)
    {
        var identity = StructuredEntityIdentity(row, useLeft, entityType);
        var scope = entityType is null ? string.Empty : VisibleScope(entityType.Value, row, intent, useLeft);
        var identityScope = entityType is RagChatEntityType.SCREEN or RagChatEntityType.ROLE
            ? row.AppName ?? (entityType == RagChatEntityType.SCREEN && intent.RelationCode == "APPLICATION_SCREEN"
                ? row.LeftCode
                : intent.ApplicationQuery ?? intent.ApplicationCode) ?? string.Empty
            : string.Empty;
        var key = entityType is null || string.IsNullOrWhiteSpace(identity)
            ? string.Empty
            : $"{entityType.Value}\u001f{identityScope}\u001f{identity}";
        return new SelectableLabelDraft
        {
            GroupIndex = groupIndex,
            ItemIndex = itemIndex,
            Row = row,
            UseLeft = useLeft,
            EntityType = entityType,
            BaseLabel = label,
            Identity = identity ?? string.Empty,
            Scope = scope,
            IdentityScope = identityScope,
            IdentityKey = key,
            Label = label,
            VisibleText = visibleText ?? label,
            ReferenceLabel = RoleReferenceLabel(row, useLeft, entityType, intent, label)
        };
    }

    private static string? StructuredEntityIdentity(RagExplorerRow row, bool useLeft, RagChatEntityType? entityType)
    {
        if (entityType is null) return null;
        var identity = useLeft ? row.LeftIdentity : row.RightIdentity;
        if (!string.IsNullOrWhiteSpace(identity)) return identity;

        // The SQL row is already typed by the catalog intent. Use its structured
        // code/name fields to key an ephemeral opaque reference; never inspect
        // rendered answer text and never persist this identifier.
        var code = useLeft ? row.LeftCode : row.RightCode;
        if (!string.IsNullOrWhiteSpace(code)) return code;

        var name = useLeft ? row.LeftName : row.RightName;
        if (string.IsNullOrWhiteSpace(name)) return null;
        if (entityType == RagChatEntityType.DEVICE)
            return string.Join("\u001f", name, row.Detail ?? string.Empty,
                row.LastSeen?.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
        return name;
    }
    private static void Disambiguate(IReadOnlyList<SelectableLabelDraft> drafts)
    {
        var repeated = drafts
            .Where(draft => draft.EntityType is not null && draft.IdentityKey.Length > 0 && draft.BaseLabel.Length > 0)
            .GroupBy(draft => $"{draft.EntityType}\u001f{draft.BaseLabel}", StringComparer.OrdinalIgnoreCase);

        foreach (var bucket in repeated)
        {
            if (bucket.Any(draft => draft.EntityType == RagChatEntityType.USER)) continue;
            var identities = bucket.GroupBy(draft => draft.IdentityKey, StringComparer.Ordinal)
                .Select(group => group.First()).ToArray();
            if (identities.Length < 2) continue;

            var scopes = identities.Select(draft => draft.Scope).ToArray();
            var distinctScopes = scopes.All(scope => !string.IsNullOrWhiteSpace(scope)) &&
                scopes.Distinct(StringComparer.OrdinalIgnoreCase).Count() == identities.Length;
            for (var index = 0; index < identities.Length; index++)
            {
                var identity = identities[index];
                var suffix = distinctScopes
                    ? identity.Scope
                    : SafeOrdinalLabel(identity.EntityType!.Value, index + 1);
                var disambiguated = $"{identity.BaseLabel} · {suffix}";
                foreach (var draft in bucket.Where(candidate => candidate.IdentityKey == identity.IdentityKey))
                {
                    draft.Label = disambiguated;
                    if (draft.EntityType != RagChatEntityType.USER)
                        draft.VisibleText = disambiguated;
                }
            }
        }
    }

    private static string SafeOrdinalLabel(RagChatEntityType type, int ordinal) => type switch
    {
        RagChatEntityType.DEVICE => $"dispositivo {ordinal}",
        RagChatEntityType.SCREEN => $"pantalla {ordinal}",
        RagChatEntityType.ROLE => $"rol {ordinal}",
        RagChatEntityType.USER => $"usuario {ordinal}",
        RagChatEntityType.COMPANY => $"compañía {ordinal}",
        _ => $"aplicación {ordinal}"
    };

    private static string UserEmailLabel(string? userName, IReadOnlyDictionary<string, string> userEmailByName) =>
        userName is not null && userEmailByName.TryGetValue(userName, out var email) && IsValidSelectableEmail(email)
            ? email
            : "Correo no registrado.";

    private static bool HasSelectableEmail(string? userName, IReadOnlyDictionary<string, string> userEmailByName) =>
        userName is not null && userEmailByName.TryGetValue(userName, out var email) && IsValidSelectableEmail(email);

    private static RagChatEntityReference? CreateReference(
        SelectableLabelDraft draft,
        IDictionary<(RagChatEntityType Type, string Scope, string Identity), Guid> identifiers)
    {
        if (draft.EntityType is null || string.IsNullOrWhiteSpace(draft.Identity) ||
            string.IsNullOrWhiteSpace(draft.Label) || draft.Label.Length > 2000)
            return null;

        var type = draft.EntityType.Value;
        var key = (type, draft.IdentityScope, draft.Identity);
        if (!identifiers.TryGetValue(key, out var id))
        {
            id = Guid.NewGuid();
            identifiers.Add(key, id);
        }

        var referenceLabel = draft.EntityType == RagChatEntityType.ROLE ? draft.ReferenceLabel : draft.Label;
        return new RagChatEntityReference(type, id, referenceLabel, referenceLabel);
    }

    private static string RoleReferenceLabel(
        RagExplorerRow row,
        bool useLeft,
        RagChatEntityType? entityType,
        RagChatIntent intent,
        string fallback)
    {
        if (entityType != RagChatEntityType.ROLE) return fallback;

        var roleName = useLeft ? row.LeftName : row.RightName;
        var roleCode = useLeft ? row.LeftCode : row.RightCode;
        var role = string.IsNullOrWhiteSpace(roleName) ? roleCode?.Trim() : roleName.Trim();
        var application = row.AppName ?? ExtractApplicationFromDetail(row.Detail) ?? intent.ApplicationQuery ?? intent.ApplicationCode;
        if (string.IsNullOrWhiteSpace(application) && !useLeft &&
            intent.RelationCode == "SCREEN_ROLE" && intent.DirectionCode == "LEFT_TO_RIGHT")
            application = ScreenApplicationScope(row);
        if (string.IsNullOrWhiteSpace(role) || string.IsNullOrWhiteSpace(application)) return fallback;

        return $"{role}-{application.Trim()}";
    }

    private static string VisibleScope(
        RagChatEntityType type,
        RagExplorerRow row,
        RagChatIntent intent,
        bool useLeft)
    {
        var code = useLeft ? row.LeftCode : row.RightCode;
        return type switch
        {
            RagChatEntityType.SCREEN or RagChatEntityType.ROLE =>
                row.AppName ?? (type == RagChatEntityType.SCREEN && intent.RelationCode == "APPLICATION_SCREEN"
                    ? row.LeftCode
                    : intent.ApplicationQuery ?? intent.ApplicationCode) ?? string.Empty,
            RagChatEntityType.USER or RagChatEntityType.COMPANY or RagChatEntityType.APPLICATION => code ?? string.Empty,
            _ => string.Empty
        };
    }

    private static RagChatEntityType? EntityTypeFor(RagChatIntent intent, bool useLeft)
    {
        if (intent.CatalogEntityType is { } catalogType && intent.ListEntityOnly) return useLeft ? catalogType : null;
        if (intent.RelationCode == "ROLE_DESCRIPTION")
            return useLeft ? RagChatEntityType.ROLE : null;
        if (intent.RelationCode is "USER_EMAIL" or "USER_PHONE")
            return useLeft ? RagChatEntityType.USER : null;

        (RagChatEntityType, RagChatEntityType)? pair = intent.RelationCode switch
        {
            "COMPANY_APPLICATION" => (RagChatEntityType.COMPANY, RagChatEntityType.APPLICATION),
            "APPLICATION_SCREEN" => (RagChatEntityType.APPLICATION, RagChatEntityType.SCREEN),
            "SCREEN_ROLE" => (RagChatEntityType.SCREEN, RagChatEntityType.ROLE),
            "ROLE_USER" => (RagChatEntityType.ROLE, RagChatEntityType.USER),
            "APPLICATION_USER" => (RagChatEntityType.APPLICATION, RagChatEntityType.USER),
            "USER_DEVICE" => (RagChatEntityType.USER, RagChatEntityType.DEVICE),
            "USER_VISIBLE_SCREENS" => (RagChatEntityType.USER, RagChatEntityType.SCREEN),
            "APPLICATION_ROLE" => (RagChatEntityType.APPLICATION, RagChatEntityType.ROLE),
            "COMPANY_SCREEN" => (RagChatEntityType.COMPANY, RagChatEntityType.SCREEN),
            "COMPANY_ROLE" => (RagChatEntityType.COMPANY, RagChatEntityType.ROLE),
            "COMPANY_APPLICATION_USER" => (RagChatEntityType.COMPANY, RagChatEntityType.USER),
            _ => null
        };
        if (pair is null) return null;
        var forward = pair.Value;
        if (intent.DirectionCode == "RIGHT_TO_LEFT")
            forward = (forward.Item2, forward.Item1);
        return useLeft ? forward.Item1 : forward.Item2;
    }

    private static IReadOnlyList<RagChatTextFragment> PlainText(string text) =>
        [new RagChatTextFragment(text)];

    private static IReadOnlyList<RagChatTextFragment> EntityText(string text, RagChatEntityReference? reference) =>
        [new RagChatTextFragment(text, reference)];
}
