using System.Reflection;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Models.RagMarVirtual;

public static class Spec007D005ApplicationRoleTests
{
    private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Static;
    private sealed class Catalog
    {
        public IReadOnlyList<RagExplorerRow> Applications { get; init; } = [];
        public IReadOnlyList<RagExplorerRow> Screens { get; init; } = [];
        public List<RagChatEntityType> Calls { get; } = [];
        public RagChatEntityType? FailOn { get; init; }
        public Task<IReadOnlyList<RagExplorerRow>> Read(RagChatEntityType type, CancellationToken ct)
        {
            Calls.Add(type);
            ct.ThrowIfCancellationRequested();
            if (type == FailOn) throw new InvalidOperationException("Synthetic catalog failure.");
            return Task.FromResult(type == RagChatEntityType.APPLICATION ? Applications : Screens);
        }
    }
    private static RagExplorerRow App(string code, string? name = null) => new(name ?? "Aplicación sintética", code, null, null, "Activa", null, null, null);
    private static RagExplorerRow Screen(string code, string title, string? detail = null) => new(title, code, null, null, "Activa", null, detail, null);
    private static RagChatIntent Resolve(string question) =>
        (RagChatIntent?)typeof(RagMarVirtualController).GetMethod("ResolveDeterministicIntent", Flags)!.Invoke(null, [question, null])
        ?? throw new Exception("Synthetic control query must already resolve deterministically.");
    private static RagChatIntent Refine(string question, RagChatIntent intent, Catalog catalog, CancellationToken ct = default)
    {
        Func<RagChatEntityType, CancellationToken, Task<IReadOnlyList<RagExplorerRow>>> read = catalog.Read;
        return ((Task<RagChatIntent>)typeof(RagMarVirtualController).GetMethod("RefineImplicitRoleSourceAsync", Flags)!
            .Invoke(null, [question, intent, read, ct])!).GetAwaiter().GetResult();
    }
    private static void CallsAre(Catalog catalog, params RagChatEntityType[] expected)
    {
        if (!catalog.Calls.SequenceEqual(expected)) throw new Exception("Only the required official catalog types may be read, once and in order.");
    }
    private static void IsApplication(RagChatIntent intent, string code)
    {
        if (intent is not { Intent: "query", RelationCode: "APPLICATION_ROLE", DirectionCode: "LEFT_TO_RIGHT",
                SourceEntityType: RagChatEntityType.APPLICATION, OutputEntityType: RagChatEntityType.ROLE,
                SubjectQuery: null, CompanyQuery: null, NeedsClarification: false } || intent.ApplicationQuery != code)
            throw new Exception("An exact official application code must use APPLICATION_ROLE with only its exact application filter.");
    }
    private static void IsUnselectedClarification(RagChatIntent intent)
    {
        if (intent is not { RelationCode: "NONE", NeedsClarification: true, SourceEntityType: null, OutputEntityType: null,
                SubjectQuery: null, ApplicationQuery: null } || string.IsNullOrWhiteSpace(intent.ClarificationText))
            throw new Exception("An ambiguous source must clarify without selecting an entity or executing a relationship.");
    }

    public static void ExactCodeWinsOverFuzzyScreen()
    {
        foreach (var verb in new[] { "busca", "lista" })
        {
            const string code = "QA_APP_D005.7";
            var question = verb + " los roles de qa_app_d005.7";
            var catalog = new Catalog { Applications = [App(code)], Screens = [Screen("QA_SCREEN", "Pantalla QA_APP_D005.7", code)] };
            IsApplication(Refine(question, Resolve(question), catalog), code);
            CallsAre(catalog, RagChatEntityType.APPLICATION, RagChatEntityType.SCREEN);
        }
    }

    public static void ExactAppScreenCollisionClarifies()
    {
        const string code = "QA_APP_D005";
        foreach (var screen in new[] { Screen(code, "Pantalla sintética"), Screen("QA_SCREEN", code.ToLowerInvariant()) })
        {
            var question = "busca los roles de " + code;
            var catalog = new Catalog { Applications = [App(code)], Screens = [screen] };
            var result = Refine(question, Resolve(question), catalog);
            IsUnselectedClarification(result);
            var message = (string)typeof(RagMarVirtualController).GetMethod("Clarification", Flags)!.Invoke(null, [result])!;
            if (message != result.ClarificationText || !message.Contains("aplicación") || !message.Contains("pantalla"))
                throw new Exception("The existing clarification route must surface the application/screen choice safely.");
            CallsAre(catalog, RagChatEntityType.APPLICATION, RagChatEntityType.SCREEN);
        }
    }

    public static void MatchingPreservesExactCodeAndScreenFallback()
    {
        foreach (var pair in new[]
        {
            ("QA_APP", App("QA_APP_EXTRA")),
            ("QA_APP", App("DIFFERENT", "QA_APP")),
            ("QA_A", App("QA_Á")),
            ("ConsultaCatálogo", App("OTHER"))
        })
        {
            var question = "lista los roles de " + pair.Item1;
            var original = Resolve(question);
            var catalog = new Catalog { Applications = [pair.Item2] };
            if (!ReferenceEquals(Refine(question, original, catalog), original))
                throw new Exception("Without an exact application code the original screen resolution and its filters must remain unchanged.");
            CallsAre(catalog, RagChatEntityType.APPLICATION);
        }
        var accented = new Catalog { Applications = [App("QA_Á")] };
        const string exact = "busca los roles de qa_á.";
        IsApplication(Refine(exact, Resolve(exact), accented), "QA_Á");
    }

    public static void ExplicitFramesAndCaptureStayOutside()
    {
        foreach (var question in new[]
        {
            "lista los roles de la aplicación QA_APP_D005",
            "Dame los roles de la pantalla QA_SCREEN",
            "Qué roles dan acceso a QA_SCREEN en QA_APP_D005",
            "¿Qué roles tiene HINEBA?",
            "dame los roles de qa.synthetic@example.test en QA_APP_D005"
        })
        {
            var original = Resolve(question);
            var catalog = new Catalog { Applications = [App("QA_SCREEN")] };
            if (!ReferenceEquals(Refine(question, original, catalog), original))
                throw new Exception("Explicit application/screen/user frames must retain their existing resolver.");
            CallsAre(catalog);
        }
        var untrustedScreenCandidate = Resolve("lista los roles de QA_SCREEN");
        foreach (var question in new[] { "Dar de alta una compañía", "Código: QA | Nombre: Sintético", "busca los ususarios", "roles asociados a la pantalla QA_SCREEN" })
        {
            var catalog = new Catalog();
            if (!ReferenceEquals(Refine(question, untrustedScreenCandidate, catalog), untrustedScreenCandidate))
                throw new Exception("A candidate intent must not manufacture the original implicit role-source question.");
            CallsAre(catalog);
        }
    }

    public static void DuplicateAppCodesNeverPickFirst()
    {
        const string question = "lista los roles de QA_DUP";
        var catalog = new Catalog { Applications = [App("QA_DUP", "Sintética A"), App("qa_dup", "Sintética B")] };
        IsUnselectedClarification(Refine(question, Resolve(question), catalog));
        CallsAre(catalog, RagChatEntityType.APPLICATION);
    }

    public static void CatalogFailureOrCancellationNeverFallsBack()
    {
        const string question = "busca los roles de QA_APP_D005";
        foreach (var failOn in new[] { RagChatEntityType.APPLICATION, RagChatEntityType.SCREEN })
        {
            var catalog = new Catalog { Applications = [App("QA_APP_D005")], FailOn = failOn };
            try { Refine(question, Resolve(question), catalog); throw new Exception("A failed catalog read must not return a screen fallback."); }
            catch (InvalidOperationException ex) when (ex.Message == "Synthetic catalog failure.") { }
            CallsAre(catalog, failOn == RagChatEntityType.APPLICATION ? [RagChatEntityType.APPLICATION] : [RagChatEntityType.APPLICATION, RagChatEntityType.SCREEN]);
        }
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var cancelled = new Catalog();
        try { Refine(question, Resolve(question), cancelled, cancellation.Token); throw new Exception("Cancellation must propagate without another read or fallback."); }
        catch (OperationCanceledException) { }
        CallsAre(cancelled, RagChatEntityType.APPLICATION);
    }
}
