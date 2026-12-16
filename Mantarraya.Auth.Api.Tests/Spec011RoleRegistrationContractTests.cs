using System.Reflection;
using System.Text.Json;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

internal static class Spec011RoleRegistrationContractTests
{
    private static int _passed;
    private static int _failed;

    public static int Run(string apiRoot)
    {
        _passed = 0; _failed = 0;
        RequestShapes();
        ControllerContract();
        SourceContract(apiRoot);
        Console.WriteLine($"SPEC011 Role registration contract: {_passed} passed, {_failed} failed (model/source only; no SQL/API calls).");
        return _failed == 0 ? 0 : 1;
    }

    private static void RequestShapes()
    {
        var conversation = Guid.NewGuid(); var view = Guid.NewGuid(); var operation = Guid.NewGuid();
        Check("open-valid", new RoleRegistrationOpenRequest(Guid.NewGuid()).HasValidShape());
        Check("open-empty-rejected", !new RoleRegistrationOpenRequest(Guid.Empty).HasValidShape());
        Check("view-valid", new RoleRegistrationViewRequest(conversation, view, operation).HasValidShape());
        Check("application-guid-valid", Capture("APPLICATION", Guid.NewGuid().ToString()).HasValidShape());
        Check("name-one-valid", Capture("NAME", "R").HasValidShape());
        Check("name-fifty-valid", Capture("NAME", new string('R', 50)).HasValidShape());
        Check("name-empty-rejected", !Capture("NAME", "").HasValidShape());
        Check("name-whitespace-rejected", !Capture("NAME", "  ").HasValidShape());
        Check("name-fifty-one-rejected", !Capture("NAME", new string('R', 51)).HasValidShape());
        Check("description-null-valid", Capture("DESCRIPTION", null).HasValidShape());
        Check("description-two-hundred-valid", Capture("DESCRIPTION", new string('d', 200)).HasValidShape());
        Check("description-two-hundred-one-rejected", !Capture("DESCRIPTION", new string('d', 201)).HasValidShape());
        Check("unknown-field-rejected", !Capture("APPLICATION", "not-guid").HasValidShape());
        Check("unknown-field-name-rejected", !Capture("application", Guid.NewGuid().ToString()).HasValidShape());
        Check("extra-client-actor-rejected", !new RoleRegistrationOpenRequest(Guid.NewGuid())
        {
            Extra = new Dictionary<string, JsonElement> { ["actorId"] = JsonDocument.Parse("1").RootElement }
        }.HasValidShape());
        Check("confirm-revision-valid", new RoleRegistrationActionRequest(conversation, view, operation, 1).HasValidShape());
        Check("confirm-zero-revision-rejected", !new RoleRegistrationActionRequest(conversation, view, operation, 0).HasValidShape());
        Check("status-valid", new RoleRegistrationStatusRequest(operation).HasValidShape());
        Check("cancel-valid", new RoleRegistrationCancelRequest(conversation, view, operation).HasValidShape());
    }

    private static RoleRegistrationCaptureRequest Capture(string field, string? value) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, field, value);

    private static void ControllerContract()
    {
        var type = typeof(RagMarVirtualRoleRegistrationController);
        Check("versioned-route", type.GetCustomAttribute<RouteAttribute>()?.Template == "api/RAG-MarVirtual/role-registration/v1");
        Check("faro-policy", type.GetCustomAttribute<AuthorizeAttribute>()?.Policy == Mantarraya.Auth.Api.Services.RagMarVirtualAccessPolicy.Name);
        foreach (var endpoint in new[] { "Open", "View", "Capture", "Confirm", "Status", "Cancel" })
            Check($"{endpoint.ToLowerInvariant()}-post", type.GetMethod(endpoint)?.GetCustomAttribute<HttpPostAttribute>() is not null);
    }

    private static void SourceContract(string apiRoot)
    {
        var repository = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Data", "RoleRegistrationRepository.cs"));
        var controller = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Controllers", "Rag", "RagMarVirtualRoleRegistrationController.cs"));
        var program = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Program.cs"));
        var sql = File.ReadAllText(Path.Combine(apiRoot, "DataBase", "RAG-MarVirtual", "SPEC011", "001_RoleRegistration.sql"));
        Check("repo-only-parameterized-procedure", repository.Contains("MARVIRTUAL.Chat_RoleRegistration", StringComparison.Ordinal) && repository.Contains("commandType: CommandType.StoredProcedure", StringComparison.Ordinal) && !repository.Contains("INSERT security.Roles", StringComparison.Ordinal));
        Check("repository-sends-actor-session", repository.Contains("OperatorUserId", StringComparison.Ordinal) && repository.Contains("OperatorApplicationId", StringComparison.Ordinal));
        Check("no-client-actor-fields", !File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Models", "RagMarVirtual", "RoleRegistrationContracts.cs")).Contains("ActorUserId", StringComparison.Ordinal));
        Check("controller-validates-ELFARO-session", controller.Contains("applicationCode") && controller.Contains("\"ELFARO\"", StringComparison.Ordinal));
        Check("controller-maps-duplicate-and-unknown", controller.Contains("ROLE_ALREADY_EXISTS", StringComparison.Ordinal) && controller.Contains("OPERATION_UNKNOWN", StringComparison.Ordinal));
        Check("DI-registers-role-repository", program.Contains("AddScoped<RoleRegistrationRepository>()", StringComparison.Ordinal));
        Check("sql-confirms-role-and-no-assignments", sql.Contains("INSERT security.Roles(ApplicationId,Name,Description)", StringComparison.Ordinal) && !sql.Contains("INSERT security.RoleScreens", StringComparison.Ordinal) && !sql.Contains("INSERT security.UserRoles", StringComparison.Ordinal));
        Check("sql-replays-committed-confirm", sql.Contains("IF @StoredStatus='COMMITTED'", StringComparison.Ordinal));
    }

    private static void Check(string name, bool condition)
    {
        if (condition) { _passed++; return; }
        _failed++;
        Console.Error.WriteLine($"FAIL {name}");
    }
}
