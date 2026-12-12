using System.Reflection;
using System.Text.Json;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Mantarraya.Auth.Api.Services;

public static class Spec007BuscaQueryAliasesTests
{
    private static RagChatIntent? Resolve(string question, RagChatContext? context = null) =>
        (RagChatIntent?)typeof(RagMarVirtualController)
            .GetMethod("ResolveDeterministicIntent", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [question, context]);

    private static RagChatIntent Equivalent(string literal, string canonical)
    {
        var expected = Resolve(canonical) ?? throw new Exception("Canonical synthetic query must resolve.");
        var actual = Resolve(literal) ?? throw new Exception("Literal busca query must resolve deterministically.");
        if (expected.NeedsClarification || actual.NeedsClarification ||
            JsonSerializer.Serialize(expected) != JsonSerializer.Serialize(actual))
            throw new Exception("Literal and canonical queries must retain every intent field and filter.");
        return actual;
    }

    public static void CatalogPairs()
    {
        foreach (var pair in new[]
        {
            ("busca las compañias", "lista las compañías", RagChatEntityType.COMPANY, "COMPANY_APPLICATION"),
            ("busca las pantallas", "lista las pantallas", RagChatEntityType.SCREEN, "APPLICATION_SCREEN"),
        })
        {
            var intent = Equivalent(pair.Item1, pair.Item2);
            if (intent.CatalogEntityType != pair.Item3 || intent.RelationCode != pair.Item4 || !intent.ListEntityOnly ||
                intent.SubjectQuery is not null || intent.ApplicationQuery is not null || intent.CompanyQuery is not null)
                throw new Exception("The approved global catalog pair must preserve entity, relation and absence of filters.");
        }
        var turnno = Equivalent("dime las pantallas de TURNNO", "lista las pantallas de TURNNO");
        if (turnno.RelationCode != "APPLICATION_SCREEN" || turnno.ApplicationQuery != "TURNNO")
            throw new Exception("Existing TURNNO dime/lista pair must remain unchanged.");
    }

    public static void RoleAndRelationFilters()
    {
        var role = Equivalent("busca los roles de HINEBA", "lista los roles de HINEBA");
        if (role.RelationCode != "SCREEN_ROLE" || role.DirectionCode != "LEFT_TO_RIGHT" ||
            role.SubjectQuery != "HINEBA" || role.ApplicationQuery is not null || role.CompanyQuery is not null)
            throw new Exception("The busca alias must keep the existing canonical SCREEN_ROLE path and HINEBA filter.");

        var filtered = Equivalent("busca los roles de QA_SCREEN en la aplicación SPEC006CHAT68QA_APP_A",
            "lista los roles de QA_SCREEN en la aplicación SPEC006CHAT68QA_APP_A");
        if (filtered.SubjectQuery != "QA_SCREEN" || filtered.ApplicationQuery != "SPEC006CHAT68QA_APP_A")
            throw new Exception("The alias must preserve both the exact synthetic screen and application filter.");

        var company = Equivalent("busca las pantallas de la compañía QA_Á en la aplicación SPEC006CHAT68QA_APP_A",
            "lista las pantallas de la compañía QA_Á en la aplicación SPEC006CHAT68QA_APP_A");
        if (company.CompanyQuery != "QA_Á" || company.ApplicationQuery != "SPEC006CHAT68QA_APP_A" || company.ListEntityOnly)
            throw new Exception("Company and application filters must stay exact and must not broaden to a global catalog.");
    }

    public static void CapturePointLookupAndContextStaySeparate()
    {
        const string code = "S007_0123456789abcdef0123456789abcdef_NEW";
        var point = Resolve("busca la compañía " + code);
        if (point is not { CatalogEntityType: RagChatEntityType.COMPANY, ListEntityOnly: true } || point.CompanyQuery != code ||
            RagChatCatalogLanguage.Parse("busca la compañía " + code) is not null)
            throw new Exception("A point company-code lookup must retain its exact filter instead of becoming an unfiltered catalog.");
        foreach (var question in new[] { "Dar de alta una compañía", "busca dar de alta una compañía", "Código: QA | Nombre: Alta sintética" })
            if (RagChatCatalogLanguage.Parse(question) is not null || Resolve(question)?.CatalogEntityType is not null)
                throw new Exception("Read-only listing aliases must not capture registration commands or capture fields.");

        var noContext = Resolve("busca los ususarios");
        if (noContext is not { NeedsClarification: true, CatalogEntityType: null, ApplicationQuery: null })
            throw new Exception("The approved typo without context must keep asking for an application, not list users globally.");
        var context = new RagChatContext("APPLICATION_USER", "LEFT_TO_RIGHT", "SYNTH_USER_FILTER", null,
            "SPEC006CHAT68QA_APP_A", true, DateTime.UtcNow.AddMinutes(5));
        var follow = Resolve("busca los ususarios", context);
        if (follow is not { RelationCode: "APPLICATION_USER", ListEntityOnly: true, CatalogEntityType: null } ||
            follow.SubjectQuery != context.SubjectQuery || follow.ApplicationQuery != context.ApplicationQuery || follow.CompanyQuery is not null)
            throw new Exception("The typo follow-up must retain every approved synthetic context filter.");
    }
}
