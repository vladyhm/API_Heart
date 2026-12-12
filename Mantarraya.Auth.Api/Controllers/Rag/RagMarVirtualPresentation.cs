using System.Text;
using System.Text.RegularExpressions;
using Mantarraya.Auth.Api.Models.RagMarVirtual;

namespace Mantarraya.Auth.Api.Controllers.Rag;

public sealed partial class RagMarVirtualController
{
    private static RagChatIntent WithRequestedDetails(RagChatIntent intent, string question)
    {
        var text = NormalizeText(question);
        return intent with
        {
            IncludeCodes = Regex.IsMatch(text, @"\b(?:incluye|muestra|muestrame|dame|con)\s+(?:(?:sus?|los?|las?)\s+)?(?:codigos?|claves tecnicas)\b"),
            IncludeRoutes = Regex.IsMatch(text, @"\b(?:incluye|muestra|muestrame|dame|con)\s+(?:(?:sus?|los?|las?)\s+)?rutas?\b")
        };
    }

    private static RagChatPresentation ProjectAnswer(RagChatIntent intent, IReadOnlyList<RagExplorerRow> rows)
        => ProjectAnswerWithUserEmailMap(intent, rows, null);

    private static RagChatPresentation ProjectAnswerWithUserEmailMap(
        RagChatIntent intent,
        IReadOnlyList<RagExplorerRow> rows,
        IReadOnlyDictionary<string, string>? userEmailByName)
    {
        if (rows.Count == 0)
            return new("empty", "No encontré registros activos que coincidan con esa consulta.");

        if (intent.CatalogEntityType is { } catalogType && intent.ListEntityOnly)
        {
            var definition = Mantarraya.Auth.Api.Services.RagChatCatalogLanguage.For(catalogType);
            var catalog = new RagChatPresentation("results", $"{definition.Plural} disponibles",
                Items: ProjectItems(rows, intent, definition.Name, useLeft: true));
            return userEmailByName is null
                ? AddSelectableContent(catalog, intent, rows)
                : AddSelectableContentWithUserEmails(catalog, intent, rows, userEmailByName);
        }

        if (intent.RelationCode is "USER_EMAIL" or "USER_PHONE")
        {
            var isPhone = intent.RelationCode == "USER_PHONE";
            var label = isPhone ? "Teléfono" : "Correo electrónico";
            var contactGroups = rows.GroupBy(row => EntityKey(row.LeftIdentity, row.LeftCode, row.LeftName), StringComparer.OrdinalIgnoreCase)
                .Select(group =>
                {
                    var user = group.First();
                    var title = string.IsNullOrWhiteSpace(user.LeftName) ||
                        string.Equals(user.LeftCode, user.LeftName, StringComparison.OrdinalIgnoreCase)
                        ? user.LeftCode ?? "Usuario"
                        : $"{user.LeftCode} ({user.LeftName})";
                    var value = group.Select(row => row.Detail).FirstOrDefault(detail => !string.IsNullOrWhiteSpace(detail));
                    var detail = string.IsNullOrWhiteSpace(value)
                        ? isPhone ? "Teléfono no registrado." : "Correo electrónico no registrado."
                        : $"{label}: {value}";
                    return new RagPresentationGroup(title, [], detail);
                }).ToArray();
            return AddSelectableContent(new("results", "Dato de contacto del usuario", contactGroups), intent, rows);
        }

        if (intent.RelationCode == "ROLE_DESCRIPTION")
        {
            var roleGroups = rows.GroupBy(row => EntityKey(row.LeftIdentity, row.LeftCode, row.LeftName), StringComparer.OrdinalIgnoreCase)
                .Select(group =>
                {
                    var role = group.First();
                    var title = role.LeftName ?? "Rol";
                    if (role.AppName is not null) title += $" · {role.AppName}";
                    var description = group.Select(row => row.Detail).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
                    return new RagPresentationGroup(title, [], string.IsNullOrWhiteSpace(description)
                        ? "Descripción no registrada."
                        : $"Descripción: {description}");
                }).ToArray();
            return AddSelectableContent(new("results", "Descripciones de roles", roleGroups), intent, rows);
        }

        if (intent.RelationCode == "COMPANY_APPLICATION_USER")
        {
            var groupedUsers = rows.GroupBy(row => (Company: EntityKey(row.LeftIdentity, row.LeftCode, row.LeftName), App: ExtractApplicationFromDetail(row.Detail) ?? row.Detail ?? "Aplicación"))
                .Select(group =>
                {
                    var first = group.First();
                    var heading = $"{first.LeftName ?? "Compañía"} · {group.Key.App}";
                    var users = group.DistinctBy(row => EntityKey(row.RightIdentity, row.RightCode, row.RightName)).ToArray();
                    return new RagPresentationGroup(heading, ProjectItems(users, intent, "Usuario"),
                        "La habilitación por aplicación no acredita pertenencia a la compañía.");
                }).ToArray();
            return AddSelectableContent(new("results", "Usuarios habilitados por aplicación de la compañía", groupedUsers), intent, rows);
        }

        var left = EntityName(intent.RelationCode, intent.DirectionCode, false);
        var right = EntityName(intent.RelationCode, intent.DirectionCode, true);
        if (intent.ListEntityOnly)
        {
            var listOnRight = intent.RelationCode == "APPLICATION_USER" && intent.DirectionCode == "LEFT_TO_RIGHT";
            var listEntity = listOnRight ? right : left;
            var list = rows.DistinctBy(row => listOnRight
                ? EntityKey(row.RightIdentity, row.RightCode, row.RightName)
                : EntityKey(row.LeftIdentity, row.LeftCode, row.LeftName));
            var applicationUserListHasScope = intent.RelationCode == "APPLICATION_USER" &&
                intent.DirectionCode == "LEFT_TO_RIGHT" &&
                !string.IsNullOrWhiteSpace(intent.ApplicationQuery);
            var listPresentation = new RagChatPresentation("results", $"{PluralizeEntity(listEntity)} disponibles",
                    Items: ProjectItems(list, intent, listEntity, useLeft: !listOnRight),
                    Suggestion: applicationUserListHasScope ||
                        intent.RelationCode == "APPLICATION_USER" && intent.DirectionCode == "RIGHT_TO_LEFT"
                        ? null
                        : intent.RelationCode is "COMPANY_APPLICATION" or "APPLICATION_SCREEN" or "SCREEN_ROLE"
                            or "ROLE_USER" or "APPLICATION_USER" or "USER_DEVICE"
                            ? $"¿De cuál quieres consultar {PluralizeEntity(right).ToLowerInvariant()}?"
                            : null);
            return userEmailByName is null
                ? AddSelectableContent(listPresentation, intent, rows)
                : AddSelectableContentWithUserEmails(listPresentation, intent, rows, userEmailByName);
        }

        var groups = rows.GroupBy(row => (Identity: EntityKey(row.LeftIdentity, row.LeftCode, row.LeftName),
            Scope: row.AppName is not null ? row.AppName : intent.RelationCode is "ROLE_USER" or "COMPANY_SCREEN" or "COMPANY_ROLE" ? ExtractApplicationFromDetail(row.Detail) ?? (intent.RelationCode == "ROLE_USER" ? intent.ApplicationQuery : row.Detail) : null)).ToArray();
        var repeatedGroups = groups.GroupBy(group => group.First().LeftName ?? left, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new List<RagPresentationGroup>();
        foreach (var group in groups)
        {
            var head = group.First();
            var name = head.LeftName ?? left;
            var title = DisplayLabel(name, head.LeftCode, left, intent.IncludeCodes, repeatedGroups.Contains(name));
            var appScope = head.AppName ?? (intent.RelationCode is "ROLE_USER" or "COMPANY_SCREEN" or "COMPANY_ROLE" or "APPLICATION_ROLE" ? ExtractApplicationFromDetail(head.Detail) ?? (intent.RelationCode == "ROLE_USER" ? intent.ApplicationQuery : null) : null);
            if (appScope is not null) title += $" · {appScope}";
            if (head.LeftStatus is not null && !IsActiveStatus(head.LeftStatus))
                title += $" ({head.LeftStatus})";

            var distinct = group.DistinctBy(row => EntityKey(row.RightIdentity, row.RightCode, row.RightName)).ToArray();
            var statuses = distinct.Select(row => row.RightStatus).Distinct().ToArray();
            var common = statuses.Length == 1 && !IsActiveStatus(statuses[0]) ? statuses[0] : null;
            var attributes = new List<string>();
            if (left == "Rol")
            {
                var descriptions = group.Select(row => row.Detail).Where(value => !string.IsNullOrWhiteSpace(value))
                    .Distinct(StringComparer.Ordinal).ToArray();
                if (descriptions.Length == 1) attributes.Add($"Descripción: {descriptions[0]}");
            }
            if (statuses.Length == 1 && !string.IsNullOrWhiteSpace(statuses[0]) && !IsActiveStatus(statuses[0]))
                attributes.Add(right == "Rol" ? $"Estado: {statuses[0]}" : $"Estado de los resultados: {statuses[0]}");
            result.Add(new(title, ProjectItems(distinct, intent, right, commonStatus: common),
                attributes.Count == 0 ? null : string.Join(" · ", attributes)));
        }
        var presentation = new RagChatPresentation("results", $"{PluralizeEntity(right)} por {left.ToLowerInvariant()}", result);
        return userEmailByName is null
            ? AddSelectableContent(presentation, intent, rows)
            : AddSelectableContentWithUserEmails(presentation, intent, rows, userEmailByName);
    }

    private static string EntityKey(string? identity, string? code, string? name) =>
        identity ?? code ?? name ?? string.Empty;

    private static IReadOnlyList<string> ProjectItems(IEnumerable<RagExplorerRow> source, RagChatIntent intent,
        string entity, bool useLeft = false, string? commonStatus = null)
    {
        var rows = source.ToArray();
        var repeated = rows.GroupBy(row => (useLeft ? row.LeftName : row.RightName) ?? entity, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return rows.Select(row => ProjectItemLabel(row, intent, entity, useLeft, commonStatus, repeated)).ToArray();
    }

    private static IReadOnlyDictionary<string, string> ProjectItemLabelsByIdentity(
        IReadOnlyList<RagExplorerRow> rows,
        RagChatIntent intent,
        string entity,
        bool useLeft = false,
        string? commonStatus = null)
    {
        var repeated = rows.GroupBy(row => (useLeft ? row.LeftName : row.RightName) ?? entity, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return rows.ToDictionary(
            row => EntityKey(useLeft ? row.LeftIdentity : row.RightIdentity,
                useLeft ? row.LeftCode : row.RightCode,
                useLeft ? row.LeftName : row.RightName),
            row => ProjectItemLabel(row, intent, entity, useLeft, commonStatus, repeated),
            StringComparer.Ordinal);
    }

    private static string ProjectItemLabel(RagExplorerRow row, RagChatIntent intent, string entity, bool useLeft,
        string? commonStatus, IReadOnlySet<string> repeated)
    {
        var name = (useLeft ? row.LeftName : row.RightName) ?? entity;
        var code = useLeft ? row.LeftCode : row.RightCode;
        var status = useLeft ? row.LeftStatus : row.RightStatus;
        var label = DisplayLabel(name, code, entity, intent.IncludeCodes, repeated.Contains(name));
        if (status is not null && !IsActiveStatus(status) && status != commonStatus) label += $" · {status}";
        if (entity == "Rol" && !string.IsNullOrWhiteSpace(row.Detail))
        {
            var description = Regex.Match(row.Detail, @"(?:^|\s·\s)Descripción:\s*(?<value>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (description.Success && !string.IsNullOrWhiteSpace(description.Groups["value"].Value))
                label += $" · Descripción: {description.Groups["value"].Value.Trim()}";
            else if (!row.Detail.StartsWith("Aplicación ", StringComparison.OrdinalIgnoreCase))
                label += $" · Descripción: {row.Detail}";
        }
        if (entity == "Dispositivo")
        {
            if (row.Detail is not null) label += $" · {NormalizeDeviceDetailEncoding(row.Detail)}";
            if (row.LastSeen is DateTime seen) label += $" · Último registro: {seen:yyyy-MM-dd HH:mm}";
        }
        if (intent.IncludeRoutes && entity == "Pantalla" && intent.RelationCode == "APPLICATION_SCREEN" && row.Detail is not null)
            label += $" · Ruta: {row.Detail}";
        return label;
    }

    private static string NormalizeDeviceDetailEncoding(string value)
    {
        var current = value;
        var utf8 = new UTF8Encoding(false, true);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var repaired = new StringBuilder(current.Length);
            var changed = false;
            for (var index = 0; index < current.Length; index++)
            {
                var marker = current[index];
                if (marker is 'Ã' or 'Â' && index + 1 < current.Length && current[index + 1] is > '\u007f' and <= '\u00ff')
                {
                    try
                    {
                        var pair = current.Substring(index, 2);
                        var decoded = utf8.GetString(Encoding.Latin1.GetBytes(pair));
                        if (decoded.Length == 1 && decoded[0] != marker)
                        {
                            repaired.Append(decoded);
                            index++;
                            changed = true;
                            continue;
                        }
                    }
                    catch (DecoderFallbackException)
                    {
                        // Keep malformed or unrelated detail unchanged.
                    }
                }

                repaired.Append(marker);
            }

            if (!changed) break;
            current = repaired.ToString();
        }

        return current;
    }

    private static string DisplayLabel(string name, string? code, string entity, bool includeCode, bool needsDistinction)
    {
        if (entity == "Usuario")
        {
            if (string.IsNullOrWhiteSpace(code)) return name;
            if (string.IsNullOrWhiteSpace(name) || name.Equals(code, StringComparison.OrdinalIgnoreCase)) return code;
            return $"{code} ({name})";
        }

        if (string.IsNullOrWhiteSpace(code) || name.Equals(code, StringComparison.OrdinalIgnoreCase))
            return name;
        var permittedCode = entity is "Compañía" or "Aplicación" or "Pantalla" or "Pantalla visible";
        return includeCode && permittedCode
            ? $"{name} ({code})"
            : name;
    }

    private static bool IsActiveStatus(string? status) =>
        string.Equals(status, "Activa", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, "Activo", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase);

    private static string PresentationText(RagChatPresentation presentation)
    {
        var lines = new List<string> { presentation.Heading };
        foreach (var item in presentation.Items ?? []) lines.Add($"• {item}");
        foreach (var group in presentation.Groups ?? [])
        {
            lines.Add(group.Heading);
            if (group.CommonAttributes is not null) lines.Add(group.CommonAttributes);
            foreach (var item in group.Items) lines.Add($"• {item}");
        }
        if (presentation.Suggestion is not null) lines.Add(presentation.Suggestion);
        return string.Join(Environment.NewLine, lines);
    }
}
