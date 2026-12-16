using System.Reflection;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

internal static class Spec010ScreenRegistrationContractTests
{
    private static int _passed;
    private static int _failed;

    public static int Run(string apiRoot)
    {
        _passed = 0; _failed = 0;
        RequestShapeCases();
        CaptureEmptyCodeErrorCases();
        ApplicationScreenEmptyResultCases();
        EndpointPolicyCases();
        SourceContractCases(apiRoot);
        Console.WriteLine($"SPEC010 screen registration contract: {_passed} passed, {_failed} failed (model/source only; no SQL/API calls).");
        return _failed == 0 ? 0 : 1;
    }

    private static void RequestShapeCases()
    {
        var conversation = Guid.NewGuid(); var view = Guid.NewGuid(); var operation = Guid.NewGuid();
        Check("open-valid", new ScreenRegistrationOpenRequest(Guid.NewGuid()).HasValidShape());
        Check("open-first-capture-revision-one-valid", Capture("APPLICATION", Guid.NewGuid().ToString()).HasValidShape());
        Check("open-empty-key-rejected", !new ScreenRegistrationOpenRequest(Guid.Empty).HasValidShape());
        Check("view-valid", new ScreenRegistrationViewRequest(conversation, view, operation).HasValidShape());
        Check("capture-application-guid", Capture("APPLICATION", Guid.NewGuid().ToString()).HasValidShape());
        Check("capture-code-limit-80", Capture("CODE", new string('x', 80)).HasValidShape());
        Check("capture-code-empty-rejected", !Capture("CODE", "").HasValidShape());
        Check("capture-code-whitespace-rejected", !Capture("CODE", "   ").HasValidShape());
        Check("capture-code-over-limit", !Capture("CODE", new string('x', 81)).HasValidShape());
        Check("capture-route-limit-200", Capture("ROUTE", new string('/', 200)).HasValidShape());
        Check("capture-route-over-limit", !Capture("ROUTE", new string('/', 201)).HasValidShape());
        Check("capture-title-limit-120", Capture("TITLE", new string('x', 120)).HasValidShape());
        Check("capture-skip-title-null", Capture("SKIP_TITLE", null).HasValidShape());
        Check("capture-skip-sort-null", Capture("SKIP_SORT_ORDER", null).HasValidShape());
        Check("capture-sort-integer", Capture("SORT_ORDER", "0").HasValidShape());
        Check("capture-sort-invalid", !Capture("SORT_ORDER", "first").HasValidShape());
        Check("capture-skip-with-value-rejected", !Capture("SKIP_TITLE", "x").HasValidShape());
        Check("capture-unknown-field-rejected", !Capture("application", Guid.NewGuid().ToString()).HasValidShape());
        Check("capture-revision-zero-rejected", !new ScreenRegistrationCaptureRequest(conversation, view, operation, 0, "CODE", "A").HasValidShape());
        Check("action-revision-required", new ScreenRegistrationActionRequest(conversation, view, operation, 1).HasValidShape());
        Check("status-valid", new ScreenRegistrationStatusRequest(operation).HasValidShape());
        Check("cancel-valid", new ScreenRegistrationCancelRequest(conversation, view, operation).HasValidShape());
        Check("selector-search-valid", new ScreenApplicationSearchRequest("HINEBA").HasValidShape());
        Check("selector-search-empty-rejected", !new ScreenApplicationSearchRequest(" ").HasValidShape());
        Check("selector-search-over-limit-rejected", !new ScreenApplicationSearchRequest(new string('x', 101)).HasValidShape());
    }

    private static ScreenRegistrationCaptureRequest Capture(string field, string? value) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, field, value);

    private static void CaptureEmptyCodeErrorCases()
    {
        var cases = new (string Name, string Field, string? Value, string Code, string Message, string ErrorField)[]
        {
            ("code-empty", "CODE", "", "FIELD_REQUIRED", "El código es obligatorio.", "code"),
            ("code-whitespace", "CODE", "   ", "FIELD_REQUIRED", "El código es obligatorio.", "code"),
            ("code-over-limit", "CODE", new string('x', 81), "FIELD_TOO_LONG", "El código no puede exceder 80 caracteres.", "code"),
            ("route-empty", "ROUTE", "", "FIELD_REQUIRED", "La ruta es obligatoria.", "route"),
            ("route-over-limit", "ROUTE", new string('/', 201), "FIELD_TOO_LONG", "La ruta no puede exceder 200 caracteres.", "route"),
            ("title-over-limit", "TITLE", new string('x', 121), "FIELD_TOO_LONG", "El título no puede exceder 120 caracteres.", "title"),
            ("sort-order-invalid", "SORT_ORDER", "no-es-entero", "FIELD_INVALID", "El orden debe ser un número entero.", "sortOrder"),
        };

        foreach (var item in cases)
        {
            var controller = new RagMarVirtualScreenRegistrationController(
                null!, NullLogger<RagMarVirtualScreenRegistrationController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };
            var action = controller.Capture(Capture(item.Field, item.Value), CancellationToken.None).GetAwaiter().GetResult();
            var badRequest = action as BadRequestObjectResult;
            var error = badRequest?.Value as ScreenRegistrationApiError;
            Check($"{item.Name}-http-400", badRequest?.StatusCode == 400);
            Check($"{item.Name}-code", error?.Code == item.Code);
            Check($"{item.Name}-message", error?.Message == item.Message);
            Check($"{item.Name}-field", error?.Field == item.ErrorField);
        }
    }
    private static void ApplicationScreenEmptyResultCases()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var method = typeof(RagMarVirtualController).GetMethod("ApplicationScreenNoMatchText", flags)
            ?? throw new Exception("Application-screen empty result mapper is missing.");
        var intent = new RagChatIntent("query", null, null, null)
        {
            RelationCode = "APPLICATION_SCREEN", DirectionCode = "LEFT_TO_RIGHT", ApplicationQuery = "RUTTO WEB"
        };
        var activeMatch = new[] { new ScreenApplicationOption(Guid.NewGuid(), "RUTTO WEB", "RUTTO") };
        var activeMessage = (string?)method.Invoke(null, [intent, activeMatch]);
        Check("application-screen-active-without-screens-is-specific", activeMessage == "Esta aplicación no tiene pantallas asociadas.");
        var missingMessage = (string?)method.Invoke(null, [intent, Array.Empty<ScreenApplicationOption>()]);
        Check("application-screen-without-active-match-identifies-missing-application", missingMessage == "No encontré una aplicación activa con ese nombre o código. Verifica el dato e inténtalo de nuevo.");
        var otherRelation = (string?)method.Invoke(null, [intent with { RelationCode = "COMPANY_APPLICATION" }, activeMatch]);
        Check("other-relations-keep-generic-empty", otherRelation == "No encontré registros activos que coincidan con esa consulta.");
    }
    private static void EndpointPolicyCases()
    {
        var type = typeof(RagMarVirtualScreenRegistrationController);
        var route = type.GetCustomAttribute<RouteAttribute>();
        var authorize = type.GetCustomAttribute<AuthorizeAttribute>();
        Check("controller-route-versioned", route?.Template == "api/RAG-MarVirtual/screen-registration/v1");
        Check("controller-uses-faro-admin-policy", authorize?.Policy == Mantarraya.Auth.Api.Services.RagMarVirtualAccessPolicy.Name);
        foreach (var name in new[] { "Open", "View", "Capture", "Confirm", "Status", "Cancel" })
        {
            var method = type.GetMethod(name);
            Check($"{name.ToLowerInvariant()}-post-route", method?.GetCustomAttribute<HttpPostAttribute>() is not null);
        }
        var selectorType = typeof(RagMarVirtualApplicationSelectorController);
        Check("selector-route-versioned", selectorType.GetCustomAttribute<RouteAttribute>()?.Template == "api/RAG-MarVirtual/application-selector/v1");
        Check("selector-uses-faro-admin-policy", selectorType.GetCustomAttribute<AuthorizeAttribute>()?.Policy == Mantarraya.Auth.Api.Services.RagMarVirtualAccessPolicy.Name);
        Check("selector-search-post-route", selectorType.GetMethod("Search")?.GetCustomAttribute<HttpPostAttribute>()?.Template == "search");
    }

    private static void SourceContractCases(string apiRoot)
    {
        var repository = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Data", "ScreenRegistrationRepository.cs"));
        var controller = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Controllers", "Rag", "RagMarVirtualScreenRegistrationController.cs"));
        var models = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Models", "RagMarVirtual", "ScreenRegistrationContracts.cs"));
        var selector = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Controllers", "Rag", "RagMarVirtualApplicationSelectorController.cs"));
        foreach (var procedure in new[]
        {
            "ScreenRegistration_Open", "ScreenRegistration_Capture", "ScreenRegistration_View",
            "ScreenRegistration_Confirm", "ScreenRegistration_Status", "ScreenRegistration_Cancel"
        }) Check($"repository-calls-{procedure}", repository.Contains($"MARVIRTUAL.{procedure}", StringComparison.Ordinal));
        Check("repository-uses-parameterized-stored-procedure", repository.Contains("commandType: CommandType.StoredProcedure", StringComparison.Ordinal));
        Check("repository-sends-identity-and-session-claims", repository.Contains("OperatorUserId = userId", StringComparison.Ordinal) && repository.Contains("SessionApplicationId = sessionApplicationId", StringComparison.Ordinal));
        Check("controller-does-not-trust-request-actor", !models.Contains("UserId", StringComparison.Ordinal) && !models.Contains("SessionApplicationId", StringComparison.Ordinal));
        Check("controller-validates-elfaro-session-context", controller.Contains("applicationCode") && controller.Contains("\"ELFARO\"", StringComparison.Ordinal));
        Check("controller-maps-duplicate-and-unknown-confirm", controller.Contains("CODE_ALREADY_EXISTS", StringComparison.Ordinal) && controller.Contains("OPERATION_UNKNOWN", StringComparison.Ordinal));
        Check("controller-status-not-found-is-not-cancelled", controller.Contains("\"NOT_FOUND\"", StringComparison.Ordinal) && !controller.Contains("StatusCode(200, new ScreenRegistrationApiError(\"CANCELLED\"", StringComparison.Ordinal));
        Check("selector-calls-dedicated-search-method", repository.Contains("SearchActiveApplicationsAsync", StringComparison.Ordinal));
        Check("selector-repository-calls-dedicated-sp", repository.Contains("MARVIRTUAL.ScreenRegistration_SearchApplications", StringComparison.Ordinal));
        Check("selector-controller-enforces-policy", selector.Contains("RagMarVirtualAccessPolicy.Allows(User)", StringComparison.Ordinal));
    }

    private static void Check(string name, bool condition)
    {
        if (condition) { _passed++; return; }
        _failed++;
        Console.Error.WriteLine($"FAIL {name}");
    }
}
