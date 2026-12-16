using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Mantarraya.Auth.Api.Models.RagMarVirtual;

namespace Mantarraya.Auth.Api.Services;

/// <summary>Vocabulario de catálogos. Nunca reescribe nombres/IDs de consultas filtradas.</summary>
public static class RagChatCatalogLanguage
{
    public sealed record Definition(RagChatEntityType Type, string Name, string Plural, string Relation, string Direction,
        string[] SingularAliases, string[] PluralAliases);
    public sealed record Request(Definition Entity, bool IsExplicit)
    {
        public RagChatIntent ToIntent() => new("query", null, null, null)
        {
            RelationCode = Entity.Relation, DirectionCode = Entity.Direction,
            CatalogEntityType = Entity.Type, ListEntityOnly = true
        };
    }
    public static IReadOnlyList<string> ListingVerbs { get; } =
    ["traeme", "traime", "treme", "dame", "dime", "busca", "pasame", "muestrame", "ensename", "listame", "enlista", "enlistame", "enumerame", "quiero ver", "lista", "lista de", "catalogo de"];

    public static IReadOnlyList<Definition> Entities { get; } = new Definition[]
    {
        new(RagChatEntityType.COMPANY,"Compañía","Compañías","COMPANY_APPLICATION","LEFT_TO_RIGHT",["compania","empresa"],["companias","empresas"]),
        new(RagChatEntityType.APPLICATION,"Aplicación","Aplicaciones","COMPANY_APPLICATION","RIGHT_TO_LEFT",["aplicacion","app"],["aplicaciones","apps"]),
        new(RagChatEntityType.SCREEN,"Pantalla","Pantallas","APPLICATION_SCREEN","RIGHT_TO_LEFT",["pantalla","vista"],["pantallas","vistas"]),
        new(RagChatEntityType.ROLE,"Rol","Roles","ROLE_DESCRIPTION","LEFT_TO_RIGHT",["rol"],["roles"]),
        new(RagChatEntityType.USER,"Usuario","Usuarios","APPLICATION_USER","RIGHT_TO_LEFT",["usuario","cuenta"],["usuarios","cuentas"]),
        new(RagChatEntityType.DEVICE,"Dispositivo","Dispositivos","USER_DEVICE","RIGHT_TO_LEFT",["dispositivo","dispositivo registrado"],["dispositivos","dispositivos registrados"])
    };
    public static IEnumerable<string> AliasesForName(string name) => Entities.FirstOrDefault(x => x.Name == name) is { } entity
        ? entity.SingularAliases.Concat(entity.PluralAliases) : [Normalize(name)];
    public static Definition For(RagChatEntityType type) => Entities.Single(x => x.Type == type);
    public static string Normalize(string text)
    {
        var value = new string(text.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();
        return Regex.Replace(Regex.Replace(value,@"[¿?¡!.,;:]+"," "),@"\s+"," ").Trim();
    }

    /// <summary>Folds diacritics in a code-like identifier token before it is sent as an exact catalog filter.</summary>
    public static string CanonicalizeIdentifierToken(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Regex.IsMatch(value, @"^[\p{L}\p{N}_-]+$", RegexOptions.CultureInvariant))
            return value;
        return new string(value.Normalize(NormalizationForm.FormD)
            .Where(character => CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            .ToArray()).Normalize(NormalizationForm.FormC);
    }

    /// <summary>Removes the disambiguating app-code suffix from a selected role label only when it identifies the explicit app filter.</summary>
    public static string RemoveMatchingApplicationSuffix(string roleLabel, string application)
    {
        static string IdentityKey(string value) => new(Normalize(value).Where(char.IsLetterOrDigit).ToArray());
        var applicationKey = IdentityKey(application);
        for (var separator = roleLabel.LastIndexOf('-'); separator > 0; separator = roleLabel.LastIndexOf('-', separator - 1))
        {
            var suffix = roleLabel[(separator + 1)..];
            if (IdentityKey(suffix) == applicationKey)
                return roleLabel[..separator].Trim();
        }
        return roleLabel;
    }

    /// <summary>Resuelve una relación mencionada literalmente; los nombres se extraen del texto original.</summary>
    public static RagChatIntent? ParseRelation(string question)
    {
        var normalizedInput = NormalizePreservingOffsets(question);
        var normalized = normalizedInput.Text;
        // The legacy device-owner resolver represented this unsupported lookup as USER_DEVICE RTL.
        // Intercept its natural-language form before legacy resolvers can turn it into a SQL query.
        if (Regex.IsMatch(normalized,
            @"^[\s¿¡]*a\s+que\s+usuario\s+(?:corresponde|pertenece)\s+(?:(?:el|la|este|esta|ese|esa)\s+)?(?:registro\s+de\s+)?dispositivo\b",
            RegexOptions.CultureInvariant))
            return UnsupportedRelation(RagChatEntityType.DEVICE, RagChatEntityType.USER);
        string OriginalSlice(int start, int end) => SliceOriginal(question,
            normalizedInput.ToOriginalBoundary(start), normalizedInput.ToOriginalBoundary(end));
        // A role Badge inserts its visible code between the user's text and
        // the explicit application filter. In this compact grammatical frame
        // the code itself is the role anchor; keep both inserted filters.
        var selectedRoleFrame = Regex.Match(question,
            @"^[\s¿¡]*(?:(?:qu[eé]|cuales\s+son|dame|traeme|traime|pasame|muestrame|quiero\s+ver)\s+)?(?:los\s+)?usuarios?\s+(?:que\s+)?tienen\s+(?<role>[\p{Lu}\p{N}][\p{Lu}\p{N}_-]{1,99})\s+en\s+(?:(?:la|el)\s+)?(?:aplicaci[oó]n|app)\s+(?<application>[\p{L}\p{N}][\p{L}\p{N}\s_-]*?)[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (selectedRoleFrame.Success)
        {
            var role = selectedRoleFrame.Groups["role"].Value.Trim();
            var application = selectedRoleFrame.Groups["application"].Value.Trim().TrimEnd('.', '?', '!');
            // Role chips display ROLE-APPLICATION to distinguish same-named roles.
            // When the composed question also carries that application as a filter,
            // remove only the exact matching suffix; preserve the role and app text.
            role = RemoveMatchingApplicationSuffix(role, application);
            // The role is a selected catalog code (for example ADMIN or
            // SPEC006CHAT68QA_ADMIN), not an arbitrary noun such as "permisos".
            if (role.Length <= 100 && role == role.ToUpperInvariant() && application.Length is > 0 and <= 100)
                return new RagChatIntent("query", null, role, null)
                {
                    RelationCode = "ROLE_USER", DirectionCode = "LEFT_TO_RIGHT",
                    OutputEntityType = RagChatEntityType.USER, SourceEntityType = RagChatEntityType.ROLE,
                    ApplicationQuery = application, ListEntityOnly = false
                };
        }
        var appAliases = string.Join("|", For(RagChatEntityType.APPLICATION).PluralAliases.Select(Regex.Escape));
        var verbs = string.Join("|", ListingVerbs.Where(verb => verb is not ("lista" or "lista de" or "catalogo de"))
            .Select(Regex.Escape));
        var enabledAppsForCompany = Regex.Match(normalized,
            $@"^[\s¿¡]*(?:(?:que|cuales\s+son)\s+|(?:{verbs})\s+)?(?:{appAliases})\s+(?:estan\s+)?habilitadas?\s+para\s+(?<company>.+?)[?.!]*$",
            RegexOptions.CultureInvariant);
        if (enabledAppsForCompany.Success)
        {
            var company = TrimQueryTail(OriginalSlice(enabledAppsForCompany.Groups["company"].Index,
                enabledAppsForCompany.Groups["company"].Index + enabledAppsForCompany.Groups["company"].Length)
                .Trim(' ', '\t', '\r', '\n', '.', ',', '?', '!', ';'));
            if (company.Length is > 0 and <= 150)
                return new RagChatIntent("query", null, null, null)
                {
                    RelationCode = "COMPANY_APPLICATION", DirectionCode = "LEFT_TO_RIGHT",
                    OutputEntityType = RagChatEntityType.APPLICATION, SourceEntityType = RagChatEntityType.COMPANY,
                    CompanyQuery = company, ListEntityOnly = false
                };
        }
        var companyAliases = string.Join("|", For(RagChatEntityType.COMPANY).PluralAliases.Select(Regex.Escape));
        var singularAppAliases = string.Join("|", For(RagChatEntityType.APPLICATION).SingularAliases.Select(Regex.Escape));
        var enabledCompanyForApp = Regex.Match(normalized,
            $@"^[\s¿¡]*(?:(?:que|cuales\s+son|en\s+que)\s+|(?:{verbs})\s+)?(?:{companyAliases})\s+(?:estan?\s+)?habilitad[oa]s?\s+(?:para|en)\s+(?:(?:la|el)\s+)?(?:{singularAppAliases})\s+(?<application>.+?)[?.!,;:]*$",
            RegexOptions.CultureInvariant);
        if (enabledCompanyForApp.Success)
        {
            var application = TrimQueryTail(OriginalSlice(enabledCompanyForApp.Groups["application"].Index,
                enabledCompanyForApp.Groups["application"].Index + enabledCompanyForApp.Groups["application"].Length)
                .Trim(' ', '\t', '\r', '\n', '.', ',', '?', '!', ';'));
            if (application.Length is > 0 and <= 150)
                return new RagChatIntent("query", null, null, null)
                {
                    RelationCode = "COMPANY_APPLICATION", DirectionCode = "RIGHT_TO_LEFT",
                    OutputEntityType = RagChatEntityType.COMPANY, SourceEntityType = RagChatEntityType.APPLICATION,
                    ApplicationQuery = application, ListEntityOnly = false
                };
        }
        if (!HasCatalogLead(normalized)) return null;
        var mentions = FindMentions(normalized);
        if (mentions.Count < 2) return null;
        var transit = ParseCompanyTransit(mentions, OriginalSlice, normalized);
        if (transit is not null) return transit;
        var target = mentions[0];
        EntityMention? source = null;
        string between = string.Empty;
        foreach (var candidate in mentions.Skip(1))
        {
            var candidateBetween = normalized[(target.Index + target.Length)..candidate.Index];
            var candidateAlias = normalized.Substring(candidate.Index, candidate.Length);
            if (!IsRelationshipConnector(candidateBetween) ||
                candidate.Entity.Type == RagChatEntityType.USER && candidateAlias == "cuenta" &&
                Regex.IsMatch(candidateBetween, @"^\s*cuenta\b", RegexOptions.CultureInvariant) &&
                !Regex.IsMatch(candidateBetween, @"\b(?:el|la|los|las|de|del)\s*$", RegexOptions.CultureInvariant))
                continue;
            source = candidate;
            between = candidateBetween;
            break;
        }
        if (source is null) return null;

        var mapping = ResolveRelation(source.Entity.Type, target.Entity.Type, between);
        if (mapping is null)
            return UnsupportedRelation(source.Entity.Type, target.Entity.Type);

        var sourceEnd = source.Index + source.Length;
        var appSuffix = mapping.Value.Source != RagChatEntityType.APPLICATION
            ? Regex.Match(normalized[sourceEnd..], @"\s+(?:en|dentro de)\s+(?:(?:la|el)\s+)?(?:aplicacion|app)\s+", RegexOptions.CultureInvariant)
            : Match.Empty;
        var suffixStart = appSuffix.Success ? sourceEnd + appSuffix.Index : normalized.Length;
        var appFilterStart = appSuffix.Success ? suffixStart + appSuffix.Length : normalized.Length;
        var queryTail = Regex.Match(normalized[sourceEnd..suffixStart], @"\s+(?:que tenemos|tenemos|disponibles?|registrad[oa]s?|activ[oa]s?)\s*[?.!,;:]*$", RegexOptions.CultureInvariant);
        var contentEnd = queryTail.Success ? sourceEnd + queryTail.Index : suffixStart;
        var appFilter = appSuffix.Success
            ? TrimQueryTail(OriginalSlice(appFilterStart, normalized.Length).Trim(' ', '\t', '\r', '\n', '.', ',', '?', '!', ';'))
            : null;
        var originEnd = contentEnd;
        var originFilter = TrimQueryTail(OriginalSlice(sourceEnd, originEnd).Trim(' ', '\t', '\r', '\n', '.', ',', '?', '!', ';'));
        if (source.Entity.Type == RagChatEntityType.USER)
            originFilter = Regex.Replace(originFilter, @"^(?:(?:el|la|los|las)\s+)?(?:usuarios?|cuentas?)\s+", string.Empty, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Trim();
        originFilter = Regex.Replace(originFilter, @"\s+(?:que\s+)?tenemos\b.*$", string.Empty, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Trim();
        if (originFilter.Length == 0)
        {
            if (Regex.IsMatch(between, @"\b(?:esta|este|esa|ese|actual|actuales|seleccionada|seleccionado)\s*$", RegexOptions.CultureInvariant))
                return null; // Deictic references belong to the existing structured follow-up resolver.
            var name = For(source.Entity.Type).Name.ToLowerInvariant();
            return new RagChatIntent("query", null, null, null)
            {
                RelationCode = mapping.Value.Relation, DirectionCode = mapping.Value.Direction,
                OutputEntityType = target.Entity.Type, SourceEntityType = source.Entity.Type,
                // Keep the pending source selection in context. In particular,
                // APPLICATION_SCREEN follow-ups such as "HINEBA." must complete
                // the application filter instead of being classified again.
                ListEntityOnly = mapping.Value.Relation == "APPLICATION_SCREEN" &&
                    mapping.Value.Direction == "LEFT_TO_RIGHT" && source.Entity.Type == RagChatEntityType.APPLICATION,
                NeedsClarification = true, ClarificationText = $"¿Qué {name} quieres consultar?"
            };
        }

        var acceptsApplicationFilter = mapping.Value.Relation is "APPLICATION_SCREEN" or "ROLE_USER" or "SCREEN_ROLE" or "USER_VISIBLE_SCREENS" or "APPLICATION_ROLE" or "COMPANY_SCREEN" or "COMPANY_ROLE" or "COMPANY_APPLICATION_USER";
        if (appSuffix.Success && !acceptsApplicationFilter)
            return Unsupported("¿Qué filtro autorizado quieres usar para esa relación?");

        var intent = new RagChatIntent("query", null, null, null)
        {
            RelationCode = mapping.Value.Relation,
            DirectionCode = mapping.Value.Direction,
            OutputEntityType = target.Entity.Type,
            SourceEntityType = source.Entity.Type,
            ListEntityOnly = false,
            ApplicationQuery = appSuffix.Success ? appFilter : null
        };
        var resolved = mapping.Value.Relation switch
        {
            "COMPANY_APPLICATION" when mapping.Value.Direction == "LEFT_TO_RIGHT" => intent with { CompanyQuery = originFilter },
            "COMPANY_APPLICATION" => intent with { ApplicationQuery = originFilter },
            "COMPANY_SCREEN" or "COMPANY_ROLE" when mapping.Value.Direction == "LEFT_TO_RIGHT" => intent with { CompanyQuery = originFilter },
            "COMPANY_SCREEN" or "COMPANY_ROLE" => intent with { SubjectQuery = originFilter },
            "APPLICATION_SCREEN" when mapping.Value.Direction == "LEFT_TO_RIGHT" => intent with { ApplicationQuery = originFilter },
            "APPLICATION_SCREEN" => intent with { SubjectQuery = originFilter },
            "APPLICATION_ROLE" when mapping.Value.Direction == "LEFT_TO_RIGHT" => intent with { ApplicationQuery = originFilter },
            "APPLICATION_ROLE" => intent with { SubjectQuery = originFilter },
            "COMPANY_APPLICATION_USER" => intent with { CompanyQuery = originFilter },
            "SCREEN_ROLE" or "ROLE_USER" or "USER_DEVICE" or "USER_VISIBLE_SCREENS" => intent with { SubjectQuery = originFilter },
            "APPLICATION_USER" when mapping.Value.Direction == "LEFT_TO_RIGHT" => intent with { ApplicationQuery = originFilter },
            "APPLICATION_USER" => intent with { SubjectQuery = originFilter },
            _ => Unsupported("¿Qué relación autorizada entre entidades quieres consultar?")
        };
        if (resolved.RelationCode is "ROLE_USER" or "USER_VISIBLE_SCREENS" && string.IsNullOrWhiteSpace(resolved.ApplicationQuery))
            return resolved with { NeedsClarification = true, ClarificationText = "¿En qué aplicación quieres consultar esa relación?" };
        return resolved;
    }

    private static RagChatIntent? ParseCompanyTransit(IReadOnlyList<EntityMention> mentions,
        Func<int, int, string> originalSlice, string normalized)
    {
        if (mentions.Count < 3) return null;
        var first = mentions[0]; var middle = mentions[1]; var last = mentions[2];
        var firstGap = normalized[(first.Index + first.Length)..middle.Index];
        var secondGap = normalized[(middle.Index + middle.Length)..last.Index];
        if (!IsRelationshipConnector(firstGap) || !IsRelationshipConnector(secondGap)) return null;

        RagChatEntityType output; RagChatEntityType source; string relation; string direction;
        if (first.Entity.Type == RagChatEntityType.SCREEN && middle.Entity.Type == RagChatEntityType.APPLICATION && last.Entity.Type == RagChatEntityType.COMPANY)
            (output, source, relation, direction) = (RagChatEntityType.SCREEN, RagChatEntityType.COMPANY, "COMPANY_SCREEN", "LEFT_TO_RIGHT");
        else if (first.Entity.Type == RagChatEntityType.COMPANY && middle.Entity.Type == RagChatEntityType.APPLICATION && last.Entity.Type == RagChatEntityType.SCREEN)
            (output, source, relation, direction) = (RagChatEntityType.COMPANY, RagChatEntityType.SCREEN, "COMPANY_SCREEN", "RIGHT_TO_LEFT");
        else if (first.Entity.Type == RagChatEntityType.ROLE && middle.Entity.Type == RagChatEntityType.APPLICATION && last.Entity.Type == RagChatEntityType.COMPANY)
            (output, source, relation, direction) = (RagChatEntityType.ROLE, RagChatEntityType.COMPANY, "COMPANY_ROLE", "LEFT_TO_RIGHT");
        else if (first.Entity.Type == RagChatEntityType.COMPANY && middle.Entity.Type == RagChatEntityType.APPLICATION && last.Entity.Type == RagChatEntityType.ROLE)
            (output, source, relation, direction) = (RagChatEntityType.COMPANY, RagChatEntityType.ROLE, "COMPANY_ROLE", "RIGHT_TO_LEFT");
        else if (first.Entity.Type == RagChatEntityType.USER && middle.Entity.Type == RagChatEntityType.APPLICATION && last.Entity.Type == RagChatEntityType.COMPANY &&
            Regex.IsMatch(normalized, @"\b(?:habilitad[oa]s?|asignad[oa]s?)\b", RegexOptions.CultureInvariant))
            (output, source, relation, direction) = (RagChatEntityType.USER, RagChatEntityType.COMPANY, "COMPANY_APPLICATION_USER", "LEFT_TO_RIGHT");
        else return null;

        var sourceStart = last.Index + last.Length;
        var tail = normalized[sourceStart..];
        var appSuffix = Regex.Match(tail, @"\s+(?:en|dentro de)\s+(?:(?:la|el)\s+)?(?:aplicacion|app)\s+", RegexOptions.CultureInvariant);
        var end = appSuffix.Success ? sourceStart + appSuffix.Index : normalized.Length;
        var sourceFilter = TrimQueryTail(originalSlice(sourceStart, end).Trim(' ', '\t', '\r', '\n', '.', ',', '?', '!', ';'));
        if (sourceFilter.Length == 0) return Unsupported("¿Qué entidad quieres consultar?") with
            { RelationCode = relation, DirectionCode = direction, OutputEntityType = output, SourceEntityType = source, NeedsClarification = true };
        var appFilter = appSuffix.Success
            ? TrimQueryTail(originalSlice(sourceStart + appSuffix.Index + appSuffix.Length, normalized.Length).Trim(' ', '\t', '\r', '\n', '.', ',', '?', '!', ';'))
            : null;
        return new RagChatIntent("query", null, null, null)
        {
            RelationCode = relation, DirectionCode = direction, OutputEntityType = output, SourceEntityType = source,
            ListEntityOnly = false, SubjectQuery = source == RagChatEntityType.COMPANY ? null : sourceFilter,
            CompanyQuery = source == RagChatEntityType.COMPANY ? sourceFilter : null, ApplicationQuery = appFilter
        };
    }

    private static string TrimQueryTail(string value) => Regex.Replace(value,
        @"\s+(?:que tenemos|tenemos|contamos|cuentan|disponibles?|registrad[oa]s?|activ[oa]s?)\s*[?.!,;:]*$", string.Empty,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Trim();

    private static RagChatIntent UnsupportedRelation(RagChatEntityType source, RagChatEntityType target)
    {
        var message = (source, target) switch
        {
            (RagChatEntityType.USER, RagChatEntityType.COMPANY) or (RagChatEntityType.COMPANY, RagChatEntityType.USER) => "Faro no tiene un registro de pertenencia de usuarios a compañías. Puedo mostrarte las aplicaciones en las que está habilitado, sin afirmar pertenencia.",
            (RagChatEntityType.COMPANY, RagChatEntityType.DEVICE) or (RagChatEntityType.DEVICE, RagChatEntityType.COMPANY) => "Faro registra dispositivos por usuario, no por compañía. Puedo mostrarte los registros de un usuario específico.",
            (RagChatEntityType.DEVICE, RagChatEntityType.USER) => "Faro no tiene un identificador aprobado para localizar al usuario a partir del registro de un dispositivo. Puedo mostrarte los registros de un usuario específico.",
            (RagChatEntityType.APPLICATION, RagChatEntityType.DEVICE) or (RagChatEntityType.DEVICE, RagChatEntityType.APPLICATION) => "No puedo determinar qué aplicación usa un dispositivo. Faro solo registra dispositivos por usuario.",
            (RagChatEntityType.SCREEN, RagChatEntityType.DEVICE) or (RagChatEntityType.DEVICE, RagChatEntityType.SCREEN) => "Faro no registra qué pantallas abre o puede ver un dispositivo.",
            (RagChatEntityType.ROLE, RagChatEntityType.DEVICE) or (RagChatEntityType.DEVICE, RagChatEntityType.ROLE) => "Los roles se asignan a usuarios dentro de una aplicación, no a dispositivos.",
            _ => "No puedo resolver esa relación con el catálogo autorizado. Puedo consultar compañías y aplicaciones, aplicaciones y pantallas, pantallas y roles, roles y usuarios, aplicaciones y usuarios, o usuarios y dispositivos."
        };
        return new RagChatIntent("query", null, null, null)
        { RelationCode = "NONE", DirectionCode = "LEFT_TO_RIGHT", NeedsClarification = true, LocalMessage = message };
    }

    private static RagChatIntent Unsupported(string message) => new("query", null, null, null)
    {
        RelationCode = "NONE", DirectionCode = "LEFT_TO_RIGHT", NeedsClarification = true,
        ClarificationText = message
    };

    private static (string Relation, string Direction, RagChatEntityType Source)? ResolveRelation(
        RagChatEntityType source, RagChatEntityType target, string connector)
    {
        if (source == RagChatEntityType.USER && target == RagChatEntityType.SCREEN)
            return ("USER_VISIBLE_SCREENS", "LEFT_TO_RIGHT", source);
        if (source == RagChatEntityType.SCREEN && target == RagChatEntityType.USER)
            return ("USER_VISIBLE_SCREENS", "RIGHT_TO_LEFT", source);
        var pair = (source, target);
        return pair switch
        {
            (RagChatEntityType.COMPANY, RagChatEntityType.APPLICATION) => ("COMPANY_APPLICATION", "LEFT_TO_RIGHT", source),
            (RagChatEntityType.APPLICATION, RagChatEntityType.COMPANY) => ("COMPANY_APPLICATION", "RIGHT_TO_LEFT", source),
            (RagChatEntityType.APPLICATION, RagChatEntityType.SCREEN) => ("APPLICATION_SCREEN", "LEFT_TO_RIGHT", source),
            (RagChatEntityType.SCREEN, RagChatEntityType.APPLICATION) => ("APPLICATION_SCREEN", "RIGHT_TO_LEFT", source),
            (RagChatEntityType.SCREEN, RagChatEntityType.ROLE) => ("SCREEN_ROLE", "LEFT_TO_RIGHT", source),
            (RagChatEntityType.ROLE, RagChatEntityType.SCREEN) => ("SCREEN_ROLE", "RIGHT_TO_LEFT", source),
            (RagChatEntityType.ROLE, RagChatEntityType.USER) => ("ROLE_USER", "LEFT_TO_RIGHT", source),
            (RagChatEntityType.USER, RagChatEntityType.ROLE) => ("ROLE_USER", "RIGHT_TO_LEFT", source),
            (RagChatEntityType.APPLICATION, RagChatEntityType.USER) => ("APPLICATION_USER", "LEFT_TO_RIGHT", source),
            (RagChatEntityType.USER, RagChatEntityType.APPLICATION) => ("APPLICATION_USER", "RIGHT_TO_LEFT", source),
            (RagChatEntityType.APPLICATION, RagChatEntityType.ROLE) => ("APPLICATION_ROLE", "LEFT_TO_RIGHT", source),
            (RagChatEntityType.ROLE, RagChatEntityType.APPLICATION) => ("APPLICATION_ROLE", "RIGHT_TO_LEFT", source),
            (RagChatEntityType.COMPANY, RagChatEntityType.SCREEN) => ("COMPANY_SCREEN", "LEFT_TO_RIGHT", source),
            (RagChatEntityType.SCREEN, RagChatEntityType.COMPANY) => ("COMPANY_SCREEN", "RIGHT_TO_LEFT", source),
            (RagChatEntityType.COMPANY, RagChatEntityType.ROLE) => ("COMPANY_ROLE", "LEFT_TO_RIGHT", source),
            (RagChatEntityType.ROLE, RagChatEntityType.COMPANY) => ("COMPANY_ROLE", "RIGHT_TO_LEFT", source),
            (RagChatEntityType.USER, RagChatEntityType.DEVICE) => ("USER_DEVICE", "LEFT_TO_RIGHT", source),
            // DeviceRegistrations has no approved public identifier. Reverse lookup is intentionally unsupported.
            _ => null
        };
    }

    private static bool HasCatalogLead(string normalized)
    {
        var value = Regex.Replace(normalized, @"^[\s¿¡]+", string.Empty);
        if (ListingVerbs.Any(verb => value.StartsWith(verb + " ", StringComparison.Ordinal))) return true;
        return Regex.IsMatch(value, @"^(?:que|cuales\s+son|con\s+que|en\s+que)\s", RegexOptions.CultureInvariant) ||
               FindMentions(value).FirstOrDefault() is { Index: 0 };
    }

    private static bool IsRelationshipConnector(string value)
    {
        var text = Regex.Replace(value.ToLowerInvariant(), @"\b(?:la|el|las|los|un|una|unos|unas)\b", " ");
        text = Regex.Replace(text, @"[^\p{L}\p{N}_]+", " ").Trim();
        if (text.Length == 0) return false;
        return Regex.IsMatch(text, @"\b(?:de|del|desde|para|en|tiene|tienen|tenia|tenian|cuenta|cuentan|acceso|asignado|asignada|asignados|asignadas|habilitado|habilitada|habilitados|habilitadas|que|con)\b", RegexOptions.CultureInvariant);
    }

    private sealed record EntityMention(Definition Entity, int Index, int Length);
    private static readonly Regex EmailInQuery = new(@"(?<![\w.+-])[\w.+-]+@[\w.-]+\.[A-Za-z]{2,}(?![\w.-])", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static IReadOnlyList<EntityMention> FindMentions(string normalized)
    {
        var candidates = new List<EntityMention>();
        var emailSpans = EmailInQuery.Matches(normalized).Select(match => (match.Index, End: match.Index + match.Length)).ToArray();
        foreach (var entity in Entities)
        foreach (var alias in entity.SingularAliases.Concat(entity.PluralAliases).OrderByDescending(alias => alias.Length))
        {
            var pattern = $@"(?<![\p{{L}}\p{{N}}_]){Regex.Escape(alias)}(?![\p{{L}}\p{{N}}_])";
            candidates.AddRange(Regex.Matches(normalized, pattern, RegexOptions.CultureInvariant)
                .Where(match => !emailSpans.Any(span => match.Index >= span.Index && match.Index + match.Length <= span.End))
                .Select(match => new EntityMention(entity, match.Index, match.Length)));
        }
        var result = new List<EntityMention>();
        foreach (var mention in candidates.OrderBy(item => item.Index).ThenByDescending(item => item.Length))
        {
            if (result.Count > 0 && mention.Index < result[^1].Index + result[^1].Length) continue;
            if (result.Count == 0 || mention.Index != result[^1].Index) result.Add(mention);
        }
        return result;
    }

    private sealed record OffsetNormalizedText(string Text, int[] OriginalBoundaries)
    {
        public int ToOriginalBoundary(int normalizedOffset) =>
            OriginalBoundaries[Math.Clamp(normalizedOffset, 0, OriginalBoundaries.Length - 1)];
    }

    private static OffsetNormalizedText NormalizePreservingOffsets(string text)
    {
        var normalized = new StringBuilder(text.Length);
        var boundaries = new List<int> { 0 };
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            var originalStart = elements.ElementIndex;
            var originalEnd = originalStart + elements.GetTextElement().Length;
            var decomposed = elements.GetTextElement().Normalize(NormalizationForm.FormD);
            foreach (var character in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
                var lowered = char.ToLowerInvariant(character);
                normalized.Append(lowered);
                boundaries.Add(originalEnd);
            }

            // A decomposed accent contributes no normalized character, but still
            // advances the original boundary so later extracted filters stay exact.
            boundaries[^1] = originalEnd;
        }
        return new OffsetNormalizedText(normalized.ToString(), boundaries.ToArray());
    }

    private static string SliceOriginal(string original, int start, int end) =>
        start >= end ? string.Empty : original[Math.Clamp(start, 0, original.Length)..Math.Clamp(end, 0, original.Length)];

    public static Request? Parse(string question)
    {
        var normalized = Normalize(question);
        var verbPattern = "(?:" + string.Join("|", ListingVerbs.OrderByDescending(verb => verb.Length).Select(Regex.Escape)) + ")";
        foreach (var entity in Entities)
        {
            var plurals = "(?:"+string.Join("|",entity.PluralAliases.Select(Regex.Escape))+")";
            if (Regex.IsMatch(normalized,@"^(?:(?:los|las)\s+)?"+plurals+"$",RegexOptions.CultureInvariant)) return new(entity,false);
            if (Regex.IsMatch(normalized,@"^(?:todos|todas)\s+(?:(?:los|las)\s+)?"+plurals+"$",RegexOptions.CultureInvariant)) return new(entity,true);
            if (entity.SingularAliases.Contains(normalized, StringComparer.Ordinal)) continue;
            var aliases = string.Join("|",entity.SingularAliases.Concat(entity.PluralAliases).OrderByDescending(x => x.Length).Select(Regex.Escape));
            var noun = "(?:"+aliases+")";
            const string articles = @"(?:(?:todos?|todas?)\s+)?(?:(?:el|la|los|las)\s+)?";
            const string suffix = @"(?:\s+(?:que tenemos|registrad[oa]s?|disponibles?|activ[oa]s?))?";
            var patterns = new[]
            {
                @"^"+verbPattern+@"\s+"+articles+noun+suffix+"$",
                @"^que\s+"+articles+noun+@"\s+tenemos$",
                @"^cuales son\s+"+articles+noun+suffix+"$",
                @"^con que\s+"+noun+@"\s+contamos$",
                "^"+articles+noun+@"\s+(?:disponibles?|registrad[oa]s?|activ[oa]s?)$"
            };
            if (patterns.Any(pattern => Regex.IsMatch(normalized,pattern,RegexOptions.CultureInvariant))) return new(entity,true);
        }
        return null;
    }
}
