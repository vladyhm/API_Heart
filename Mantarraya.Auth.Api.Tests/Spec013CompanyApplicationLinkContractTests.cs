using System.Reflection;
using System.Text.Json;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

internal static class Spec013CompanyApplicationLinkContractTests
{
    private static int _passed;
    private static int _failed;

    internal static int Run(string apiRoot)
    {
        _passed = 0; _failed = 0;
        RequestValidation(); EndpointPolicy(); SourceContract(apiRoot);
        Console.WriteLine($"SPEC013 company-application link contract: {_passed} passed, {_failed} failed (contract/source only; no DEV writes).");
        return _failed == 0 ? 0 : 1;
    }

    private static void RequestValidation()
    {
        Check("non-empty query accepted", new CompanyApplicationEntitySearchRequest("RUTTO").HasValidShape());
        Check("empty query rejected", !new CompanyApplicationEntitySearchRequest(" ").HasValidShape());
        Check("query over 200 rejected", !new CompanyApplicationEntitySearchRequest(new string('x', 201)).HasValidShape());
        Check("valid GUID pair accepted", new CompanyApplicationLinkRequest(Guid.NewGuid(), Guid.NewGuid()).HasValidShape());
        Check("empty GUID rejected", !new CompanyApplicationLinkRequest(Guid.Empty, Guid.NewGuid()).HasValidShape());
        using var value = JsonDocument.Parse("true");
        var extra = new CompanyApplicationLinkRequest(Guid.NewGuid(), Guid.NewGuid()) { Extra = new Dictionary<string, JsonElement> { ["unexpected"] = value.RootElement } };
        Check("unknown request fields rejected", !extra.HasValidShape());
    }

    private static void EndpointPolicy()
    {
        var controller = typeof(RagMarVirtualCompanyApplicationLinkController);
        Check("versioned route", controller.GetCustomAttribute<RouteAttribute>()?.Template == "api/RAG-MarVirtual/company-application-link/v1");
        Check("Faro admin policy", controller.GetCustomAttribute<AuthorizeAttribute>()?.Policy == Mantarraya.Auth.Api.Services.RagMarVirtualAccessPolicy.Name);
        foreach (var method in new[] { "SearchCompanies", "SearchApplications", "Status", "Save" })
            Check($"{method} POST", controller.GetMethod(method)?.GetCustomAttribute<HttpPostAttribute>() is not null);
    }

    private static void SourceContract(string apiRoot)
    {
        var controller = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Controllers", "Rag", "RagMarVirtualCompanyApplicationLinkController.cs"));
        var repository = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Data", "CompanyApplicationLinkRepository.cs"));
        var program = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Program.cs"));
        var sql = File.ReadAllText(Path.Combine(apiRoot, "DataBase", "RAG-MarVirtual", "SPEC013", "001_CompanyApplicationLink.sql"));
        Check("actor and Faro application revalidated", controller.Contains("TryGetOperator()", StringComparison.Ordinal) && controller.Contains("applicationCode", StringComparison.Ordinal));
        Check("repository uses parameterized versioned SP", repository.Contains("MARVIRTUAL.CompanyApplicationLink_v1", StringComparison.Ordinal) && repository.Contains("CommandType.StoredProcedure", StringComparison.Ordinal));
        Check("repository registered", program.Contains("AddScoped<CompanyApplicationLinkRepository>()", StringComparison.Ordinal));
        Check("SQL restricts both catalogs to active entities", sql.Contains("security.GeneralCompanies", StringComparison.Ordinal) && sql.Contains("security.Applications", StringComparison.Ordinal) && sql.Contains("WHERE IsActive=1", StringComparison.Ordinal));
        var actionGuard = sql.IndexOf("IF @Action NOT IN('STATUS','SAVE')", StringComparison.Ordinal);
        var statusBranch = sql.IndexOf("IF @Action='STATUS'", StringComparison.Ordinal);
        Check("status rejects missing or inactive catalog endpoints before reporting MISSING", actionGuard >= 0 && statusBranch > actionGuard && sql.IndexOf("THROW 51301", actionGuard, StringComparison.Ordinal) < statusBranch && controller.Contains("catch (SqlException ex) { return MapSqlError(ex); }", StringComparison.Ordinal) && controller.Contains("51301 => NotFound(new CompanyApplicationLinkError(\"ENTITY_NOT_ELIGIBLE\"", StringComparison.Ordinal));
        Check("composite pair prevents duplicate and inactive reactivation", sql.Contains("SERIALIZABLE", StringComparison.Ordinal) && sql.Contains("UPDLOCK,HOLDLOCK", StringComparison.Ordinal) && sql.Contains("INSERT security.CompanyApplications", StringComparison.Ordinal) && sql.Contains("'ALREADY_ACTIVE'", StringComparison.Ordinal) && sql.Contains("'INACTIVE'", StringComparison.Ordinal));
        Check("status reads the exact composite pair", sql.Contains("ca.GeneralCompanyId=@CompanyId AND ca.ApplicationId=@ApplicationId", StringComparison.Ordinal));
    }

    private static void Check(string name, bool condition)
    {
        if (condition) { _passed++; return; }
        _failed++; Console.Error.WriteLine($"FAIL {name}");
    }
}
