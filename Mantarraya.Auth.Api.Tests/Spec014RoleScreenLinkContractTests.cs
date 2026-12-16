using System.Reflection;
using System.Text.Json;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

internal static class Spec014RoleScreenLinkContractTests
{
    private static int _passed;
    private static int _failed;

    internal static int Run(string apiRoot)
    {
        _passed = 0; _failed = 0;
        RequestValidation(); EndpointPolicy(); SourceContract(apiRoot);
        Console.WriteLine($"SPEC014 role-screen link contract: {_passed} passed, {_failed} failed (contract/source only; no DEV writes).");
        return _failed == 0 ? 0 : 1;
    }

    private static void RequestValidation()
    {
        Check("role text query accepts valid context", new RoleScreenLinkRoleSearchRequest("CHOFER", 3, null).HasValidShape());
        Check("screen text query accepts valid context", new RoleScreenLinkScreenSearchRequest("VIAJES", 4, null).HasValidShape());
        Check("role exact ID query accepts application context", new RoleScreenLinkRoleSearchRequest(null, 3, 17).HasValidShape());
        Check("screen exact ID query accepts role context", new RoleScreenLinkScreenSearchRequest(null, 17, 28).HasValidShape());
        Check("empty query without exact ID rejected", !new RoleScreenLinkRoleSearchRequest(" ", null, null).HasValidShape());
        Check("query over 200 rejected", !new RoleScreenLinkScreenSearchRequest(new string('x', 201), null, null).HasValidShape());
        Check("non-positive role context rejected", !new RoleScreenLinkScreenSearchRequest("x", 0, null).HasValidShape());
        Check("non-positive screen context rejected", !new RoleScreenLinkRoleSearchRequest("x", -1, null).HasValidShape());
        Check("non-positive exact role ID rejected", !new RoleScreenLinkRoleSearchRequest(null, null, 0).HasValidShape());
        Check("non-positive exact screen ID rejected", !new RoleScreenLinkScreenSearchRequest(null, null, -1).HasValidShape());
        Check("positive pair accepted", new RoleScreenLinkRequest(1, 2).HasValidShape());
        Check("invalid pair rejected", !new RoleScreenLinkRequest(0, 2).HasValidShape());
        using var value = JsonDocument.Parse("true");
        var extra = new RoleScreenLinkRequest(1, 2) { Extra = new Dictionary<string, JsonElement> { ["unexpected"] = value.RootElement } };
        Check("unknown pair fields rejected", !extra.HasValidShape());
    }

    private static void EndpointPolicy()
    {
        var controller = typeof(RagMarVirtualRoleScreenLinkController);
        Check("versioned route", controller.GetCustomAttribute<RouteAttribute>()?.Template == "api/RAG-MarVirtual/role-screen-link/v1");
        Check("Faro admin policy", controller.GetCustomAttribute<AuthorizeAttribute>()?.Policy == Mantarraya.Auth.Api.Services.RagMarVirtualAccessPolicy.Name);
        foreach (var method in new[] { "SearchRoles", "SearchScreens", "Status", "Save" })
            Check($"{method} POST", controller.GetMethod(method)?.GetCustomAttribute<HttpPostAttribute>() is not null);
    }

    private static void SourceContract(string apiRoot)
    {
        var api = Path.Combine(apiRoot, "Mantarraya.Auth.Api");
        var controller = File.ReadAllText(Path.Combine(api, "Controllers", "Rag", "RagMarVirtualRoleScreenLinkController.cs"));
        var repository = File.ReadAllText(Path.Combine(api, "Data", "RoleScreenLinkRepository.cs"));
        var program = File.ReadAllText(Path.Combine(api, "Program.cs"));
        var sql = File.ReadAllText(Path.Combine(apiRoot, "DataBase", "RAG-MarVirtual", "SPEC014", "001_RoleScreenLink.sql"));
        Check("controller revalidates actor and Faro context", controller.Contains("TryGetOperator()", StringComparison.Ordinal) && controller.Contains("applicationCode", StringComparison.Ordinal));
        Check("Faro admin policy applied", controller.Contains("[Authorize(Policy = RagMarVirtualAccessPolicy.Name)]", StringComparison.Ordinal));
        Check("repository uses parameterized versioned SP", repository.Contains("MARVIRTUAL.RoleScreenLink_v1", StringComparison.Ordinal) && repository.Contains("CommandType.StoredProcedure", StringComparison.Ordinal));
        Check("repository registered", program.Contains("AddScoped<RoleScreenLinkRepository>()", StringComparison.Ordinal));
        Check("role and screen tied to same application", sql.Contains("s.ApplicationId=r.ApplicationId", StringComparison.Ordinal));
        Check("searches filter active app and screen", sql.Contains("a.IsActive=1", StringComparison.Ordinal) && sql.Contains("s.IsActive=1", StringComparison.Ordinal));
        Check("exact clipboard IDs are filtered without dropping application context", sql.Contains("@RoleId IS NULL OR r.Id=@RoleId", StringComparison.Ordinal) && sql.Contains("@ScreenId IS NULL OR s.Id=@ScreenId", StringComparison.Ordinal) && sql.Contains("s.ApplicationId=r.ApplicationId", StringComparison.Ordinal));        Check("role search accepts composite selected labels", sql.Contains("CONCAT(r.Name,N'-',a.Name)", StringComparison.Ordinal));
        Check("screen search accepts composite selected labels", sql.Contains("CONCAT(COALESCE(NULLIF(s.Title,N''),s.Code),N' (',s.Code,N') · ',a.Name,N' (',a.Code,N')')", StringComparison.Ordinal));
        Check("natural key and transaction guard", sql.Contains("SERIALIZABLE", StringComparison.Ordinal) && sql.Contains("UPDLOCK,HOLDLOCK", StringComparison.Ordinal) && sql.Contains("INSERT security.RoleScreens", StringComparison.Ordinal));
        Check("no relationship delete or table change", !sql.Contains("DELETE security.RoleScreens", StringComparison.OrdinalIgnoreCase) && !sql.Contains("ALTER TABLE security.RoleScreens", StringComparison.OrdinalIgnoreCase));
        Check("exact status uses same pair", sql.Contains("rs.RoleId=@RoleId AND rs.ScreenId=@ScreenId", StringComparison.Ordinal));
    }

    private static void Check(string name, bool condition)
    {
        if (condition) { _passed++; return; }
        _failed++; Console.Error.WriteLine($"FAIL {name}");
    }
}
