using System.Reflection;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Mantarraya.Auth.Api.Services;

internal static class Spec006GeneralCatalogTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("SPEC006 Q021 common patterns and aliases map six explicit global catalogs", PatternMatrix),
        ("SPEC006 Chat68 cases 27/39 route global company catalog and preserve its expected labels", GlobalCompanyCatalog),
        ("SPEC006 Q021 catalog aliases have whole-word boundaries and preserve filters", Negatives),
        ("SPEC006 Q021 explicit catalogs outrank contextual selection without losing approved followups", ContextPrecedence),
        ("SPEC006 Q021 general catalogs project all six typed selectable entities", PresentationContract),
        ("SPEC006 Q021 global homonyms preserve application scope and hide source IDs", HomonymsAndSensitiveMetadata)
    ];
    private static void PatternMatrix()
    {
        var prefixes=new[]{"tráeme","traime","dame","dime","pásame","muéstrame","enséñame","lístame","enumérame","quiero ver","lista de","catálogo de"};
        foreach(var definition in RagChatCatalogLanguage.Entities)
        foreach(var alias in definition.SingularAliases.Concat(definition.PluralAliases))
        {
            var questions=prefixes.Select(prefix=>$"{prefix} {alias}").Concat(new[]{
                $"¿Qué {alias} tenemos?",$"¿Cuáles son {alias}?",$"¿Con qué {alias} contamos?",$"{alias} disponibles"});
            foreach(var q in questions)
            foreach(var variant in new[]{q,q.ToUpperInvariant(),q.Replace("á","a").Replace("é","e").Replace("í","i").Replace("ó","o").Replace("ñ","n")})
            {
                var request=RagChatCatalogLanguage.Parse(variant) ?? throw new Exception("Pattern missed: "+variant);
                var intent=request.ToIntent();
                if(request.Entity.Type!=definition.Type || !request.IsExplicit || intent.CatalogEntityType!=definition.Type ||
                    !intent.ListEntityOnly || intent.SubjectQuery is not null || intent.ApplicationQuery is not null || intent.CompanyQuery is not null)
                    throw new Exception("Catalog scope changed for "+variant);
            }
            foreach(var plural in definition.PluralAliases)
                if(RagChatCatalogLanguage.Parse(plural) is not { IsExplicit:false } bare || bare.Entity.Type!=definition.Type)
                    throw new Exception("Bare plural not recognized: "+plural);
        }
    }
    private static void Negatives()
    {
        foreach(var question in new[]{"permisos","dame permisos","dame superusuarios","dame los rolesextra","lista de appstore",
            "dame las aplicaciones de HINEBA","dame los usuarios de HINEBA","dame los roles de TURNNO",
            "dame las pantallas de HINEBA","compañías de la aplicación TURNNO","aplicaciones de la compañía HINEBA"})
            if(RagChatCatalogLanguage.Parse(question) is not null) throw new Exception("Generic catalog captured filter or partial alias: "+question);
        foreach(var singular in RagChatCatalogLanguage.Entities.SelectMany(x=>x.SingularAliases))
            if(RagChatCatalogLanguage.Parse(singular) is not null) throw new Exception("Bare singular must not become automatic global catalog.");
        foreach(var alias in new[]{"compañía","empresa"})
        {
            var exact=Resolve("Dame las aplicaciones de la "+alias+" SPEC006CHAT68QA_COMPANY",null)!;
            if(exact.CatalogEntityType is not null || exact.RelationCode!="COMPANY_APPLICATION" || exact.DirectionCode!="LEFT_TO_RIGHT" ||
                !string.Equals(exact.CompanyQuery,"SPEC006CHAT68QA_COMPANY",StringComparison.OrdinalIgnoreCase))
                throw new Exception("The explicit company alias became part of the company filter.");
        }
        var forward=Resolve("Dame las aplicaciones de la compañía HINEBA",null)!;
        var backward=Resolve("Compañías de la aplicación TURNNO",null)!;
        if(forward.CatalogEntityType is not null || forward.RelationCode!="COMPANY_APPLICATION" || forward.DirectionCode!="LEFT_TO_RIGHT" ||
            !string.Equals(forward.CompanyQuery,"HINEBA",StringComparison.OrdinalIgnoreCase) ||
            backward.CatalogEntityType is not null || backward.DirectionCode!="RIGHT_TO_LEFT" ||
            !string.Equals(backward.ApplicationQuery,"TURNNO",StringComparison.OrdinalIgnoreCase))
            throw new Exception("Company/application relationship filters or direction changed.");
    }

    private static void GlobalCompanyCatalog()
    {
        var questions = new[] { "Dame las compañías.", "Tráeme todas las compañías" };
        foreach (var question in questions)
        {
            var intent = Resolve(question, null) ?? throw new Exception("Global company list was not resolved.");
            if (intent.CatalogEntityType != RagChatEntityType.COMPANY || !intent.ListEntityOnly ||
                intent.RelationCode != "COMPANY_APPLICATION" || intent.CompanyQuery is not null ||
                intent.ApplicationQuery is not null || intent.SubjectQuery is not null)
                throw new Exception("The global company request lost the COMPANY catalog scope or acquired a relation filter.");

            var responseIntent = typeof(RagMarVirtualController).GetMethod("ResponseIntentForCatalog", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [intent]);
            if (!string.Equals(responseIntent as string, "COMPANY", StringComparison.Ordinal))
                throw new Exception("The response intent did not identify the effective COMPANY catalog operation.");
        }

        var relationQuestions = new[]
        {
            (Question: "Dame las aplicaciones de la compañía SPEC006CHAT68QA_COMPANY", Direction: "LEFT_TO_RIGHT"),
            (Question: "Dame las compañías de la aplicación SPEC006CHAT68QA_APP_A", Direction: "RIGHT_TO_LEFT")
        };
        foreach (var relation in relationQuestions)
        {
            var intent = Resolve(relation.Question, null) ?? throw new Exception("Explicit company/application relationship was not resolved.");
            if (intent.CatalogEntityType is not null || intent.ListEntityOnly || intent.RelationCode != "COMPANY_APPLICATION" ||
                intent.DirectionCode != relation.Direction)
                throw new Exception("A filtered company/application relationship was converted to a global catalog.");
        }

        var pairs = new[]
        {
            (Code: "MarV01", Label: "HINEBA Soluciones H y N"),
            (Code: "SPEC005PQA_CO_A", Label: "SPEC005PQA Compañía A"),
            (Code: "SPEC005PQA_CO_B", Label: "SPEC005PQA Compañía B"),
            (Code: "SPEC006CHAT68QA_COMPANY", Label: "SPEC006CHAT68QA Company"),
            (Code: "MarV02", Label: "TPRefacciones Refa")
        };
        var syntheticRows = pairs.Select((pair, index) => new RagExplorerRow(
            pair.Label, pair.Code, null, null, "Activa", null, null, null, $"company-{index + 1}")).ToArray();
        var catalog = new RagChatIntent("query", null, null, null)
        {
            RelationCode = "COMPANY_APPLICATION", DirectionCode = "LEFT_TO_RIGHT",
            CatalogEntityType = RagChatEntityType.COMPANY, ListEntityOnly = true
        };
        var presentation = (RagChatPresentation)typeof(RagMarVirtualController)
            .GetMethod("ProjectAnswer", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [catalog, syntheticRows])!;
        var observedLabels = presentation.Items ?? [];
        var references = presentation.SelectableContent?.Items?.Select(item => item.Single().Entity).ToArray() ?? [];
        if (pairs.Length != 5 || observedLabels.Count != 5 ||
            !pairs.Select(pair => pair.Label).All(label => observedLabels.Contains(label, StringComparer.Ordinal)) ||
            references.Length != 5 || references.Any(reference => reference?.EntityType != RagChatEntityType.COMPANY || reference.EntityId == Guid.Empty))
            throw new Exception("The global COMPANY projection did not preserve all five expected code-to-label rows as labels and typed references.");
    }
    private static void ContextPrecedence()
    {
        var userContext=new RagChatContext("APPLICATION_USER","RIGHT_TO_LEFT","qa@example.test",null,"HINEBA",false,DateTime.UtcNow.AddMinutes(5));
        var listContext=userContext with{ListEntityOnly=true};
        foreach(var context in new RagChatContext?[]{null,userContext,listContext,userContext with{ExpiresAtUtc=DateTime.UtcNow.AddMinutes(-1)}})
        foreach(var entity in RagChatCatalogLanguage.Entities)
        {
            var intent=Resolve("Dame "+entity.Plural,context)!;
            if(intent.CatalogEntityType!=entity.Type || intent.SubjectQuery is not null || intent.ApplicationQuery is not null || intent.CompanyQuery is not null)
                throw new Exception("Explicit global catalog inherited selection/context filters.");
        }
        foreach(var followup in new[]{("Roles","ROLE_USER"),("Dispositivos","USER_DEVICE"),("Pantallas","USER_VISIBLE_SCREENS")})
        {
            var intent=Resolve(followup.Item1,userContext)!;
            if(intent.CatalogEntityType is not null || intent.RelationCode!=followup.Item2 || intent.SubjectQuery!=userContext.SubjectQuery || intent.ApplicationQuery!="HINEBA")
                throw new Exception("Approved followup lost contextual scope.");
        }
        var all=Resolve("Todas",userContext)!;
        if(all.CatalogEntityType is not null || all.RelationCode!=userContext.RelationCode || all.SubjectQuery!=userContext.SubjectQuery)
            throw new Exception("All-followup changed its relation.");
        var companies=Resolve("Empresas",listContext)!;
        if(companies.CatalogEntityType!=RagChatEntityType.COMPANY) throw new Exception("Alias without approved followup was treated as selected name.");
        var withoutContext=Resolve("Roles",null)!;
        if(withoutContext.CatalogEntityType!=RagChatEntityType.ROLE) throw new Exception("Bare plural without context did not become global.");
    }
    private static void PresentationContract()
    {
        foreach(var definition in RagChatCatalogLanguage.Entities)
        {
            var intent=new RagChatCatalogLanguage.Request(definition,true).ToIntent();
            var rows=new[]{new RagExplorerRow("Synthetic",definition.Type==RagChatEntityType.USER?"qa@example.test":"QA_CODE",null,null,"Activa",null,null,null,"123",null,"QAAPP")};
            var method=typeof(RagMarVirtualController).GetMethod("ProjectAnswer",BindingFlags.NonPublic|BindingFlags.Static)!;
            var presentation=(RagChatPresentation)method.Invoke(null,[intent,rows])!;
            var reference=presentation.SelectableContent?.Items?.Single().Single().Entity;
            if(presentation.Items?.Count!=1 || reference?.EntityType!=definition.Type || reference.EntityId==Guid.Empty || reference.EntityId.ToString()=="123")
                throw new Exception("Catalog selection projection invalid for "+definition.Type);
        }
    }
    private static void HomonymsAndSensitiveMetadata()
    {
        foreach(var type in new[]{RagChatEntityType.SCREEN,RagChatEntityType.ROLE})
        {
            var definition=RagChatCatalogLanguage.For(type);
            var intent=new RagChatCatalogLanguage.Request(definition,true).ToIntent();
            var rows=new[]{new RagExplorerRow("Duplicado","CODE",null,null,"Activa",null,null,null,"54321",null,"APP_A"),new RagExplorerRow("Duplicado","CODE",null,null,"Activa",null,null,null,"54322",null,"APP_B")};
            var presentation=(RagChatPresentation)typeof(RagMarVirtualController).GetMethod("ProjectAnswer",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[intent,rows])!;
            var items=presentation.SelectableContent!.Items!;
            if(items.Count!=2 || items[0].Single().Entity!.EntityId==items[1].Single().Entity!.EntityId ||
                !items[0].Single().Text.Contains("APP_A",StringComparison.Ordinal) || !items[1].Single().Text.Contains("APP_B",StringComparison.Ordinal))
                throw new Exception("Global homonyms lost app distinction.");
            var json=System.Text.Json.JsonSerializer.Serialize(presentation);
            if(json.Contains("54321",StringComparison.Ordinal) || json.Contains("54322",StringComparison.Ordinal)) throw new Exception("Internal ID exposed.");
        }
        var deviceIntent=new RagChatCatalogLanguage.Request(RagChatCatalogLanguage.For(RagChatEntityType.DEVICE),true).ToIntent();
        var deviceRows=new[]{new RagExplorerRow("Registro de dispositivo (TEST)",null,null,null,"Registro activo",null,"Versión registrada QA",DateTime.UtcNow,"882233",null,null)};
        var devicePresentation=(RagChatPresentation)typeof(RagMarVirtualController).GetMethod("ProjectAnswer",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[deviceIntent,deviceRows])!;
        var serialized=System.Text.Json.JsonSerializer.Serialize(devicePresentation);
        if(serialized.Contains("882233",StringComparison.Ordinal) || serialized.Contains("InstallationId",StringComparison.OrdinalIgnoreCase) || serialized.Contains("PushToken",StringComparison.OrdinalIgnoreCase)) throw new Exception("Device metadata escaped projection.");
        var userIntent=new RagChatCatalogLanguage.Request(RagChatCatalogLanguage.For(RagChatEntityType.USER),true).ToIntent();
        var userRows=new[]{new RagExplorerRow("Nombre QA","qa.user@example.test",null,null,"Activa",null,null,null,Guid.NewGuid().ToString(),null,null)};
        var userPresentation=(RagChatPresentation)typeof(RagMarVirtualController).GetMethod("ProjectAnswer",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[userIntent,userRows])!;
        if(userPresentation.Items is not ["qa.user@example.test (Nombre QA)"] || userPresentation.SelectableContent?.Items?.Single().Single().Entity?.EntityType!=RagChatEntityType.USER)
            throw new Exception("User response lost email/name/type for the existing Angular clipboard normalizer.");
    }
    private static RagChatIntent? Resolve(string question,RagChatContext? context) =>
        (RagChatIntent?)typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[question,context]);
}
