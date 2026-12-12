using System.IdentityModel.Tokens.Jwt;
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Mantarraya.Auth.Api.Controllers;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.HinebaCatalog;
using Mantarraya.Auth.Api.Services;
using Mantarraya.Auth.Api;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

internal static class HinebaCatalogContractTests
{
    internal static readonly Guid UserA = Guid.Parse("36EAB913-7DD0-4D42-BEE1-F0697F25BF60");
    internal static readonly Guid HinebaApplication = Guid.Parse("1F617ABD-04D7-F111-BF5B-000D3AFBE155");
    internal static readonly Guid HinebaAppApplication = Guid.Parse("ECE928A9-93E3-F111-91F2-000D3AF7A76F");

    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("SPEC006 catalog search validates and forwards only authenticated scope", SearchUsesAuthenticatedScope),
        ("SPEC027 external application can use the three product read routes", Spec027ExternalProductReadRoutes),
        ("SPEC027 real repository permits mobile reads and rejects mobile export before SQL", Spec027MobileRepositoryGuards),
        ("SPEC027 SQL authorization errors map to generic 403", Spec027AuthorizationErrorMapping),
        ("SPEC027 SQL installer and rollback stay within the three approved procedures", Spec027SqlPatchScope),
        ("SPEC006 catalog search enforces and reflects the three explicit query modes", SearchModesAreExplicitlyForwarded),
        ("SPEC008 active search correction filters text results and result details safely", ActiveSearchCorrectionScriptPreservesScopeAndGuards),
        ("SPEC006 catalog rejects invalid and caller-supplied identity fields", InvalidRequestsAreRejected),
        ("SPEC006 catalog maps unauthenticated and unauthorized callers", AuthorizationStatusCodes),
        ("SPEC006 catalog projects exact groups and facets from seven result sets", ResultSetProjectionPreservesExactGroups),
        ("SPEC020 catalog export is body-only, complete, and protected in RAG-INVENTORY", Spec020ExportContract),
        ("SPEC006 catalog recent searches and Swagger stay in their approved contracts", RecentSearchesAndSwaggerContract),
        ("SPEC007 catalog exposes detail, brands, and writes in RAG-INVENTORY", Spec007RoutesAndSwaggerContract),
        ("SPEC007 catalog rejects caller authority fields and enforces access", Spec007RequestAndAuthorizationContract),
        ("SPEC007 catalog maps missing and conflicting records without database details", Spec007ErrorContract),
        ("SPEC008 catalog exposes protected product deactivation in RAG-INVENTORY", Spec008DeactivateRouteContract),
        ("SPEC008 catalog rejects invalid IDs and caller-supplied authority", Spec008DeactivateAuthorizationContract),
        ("SPEC008 catalog maps delete errors without exposing database details", Spec008DeactivateErrorContract),
        ("SPEC009 catalog creates products and details through protected body-only routes", Spec009CreateRoutesContract),
        ("SPEC009 catalog validates create bodies, authorization, and output errors", Spec009CreateValidationContract),
        ("SPEC015 admin catalog request DTOs enforce filters, state, and strict payloads", Spec015AdminDtoValidation),
        ("SPEC015 admin catalog maps nullable UTC timestamps, ranges, and status", Spec015AdminResponseMapping),
        ("SPEC015 SQL errors map to stable status codes without leaking details", Spec015SqlErrorMapping),
        ("SPEC016 HINVENTAS cannot read admin catalog endpoints", Spec016AdminListingAuthorization),
        ("SPEC017 description update identifies a family group by code and familyId", Spec017ReferenceDescriptionGroupContract),
        ("SPEC017 detail response passes shared group quantity independently from productFamilyId", Spec017GeneralQuantityHeaderContract),
        ("SPEC017 search contract includes group quantity for a closed header", Spec017ClosedHeaderSearchContract),
        ("SPEC021 BI class and decimal migrations preserve contracts and safe catalog cardinality", Spec021ClassAndDecimalScripts),
        ("SPEC013 B1 offline SQL contains additive idempotency migration safeguards", Spec013B1MigrationContract),
        ("SPEC013 B1 offline SQL serializes operation and balance with atomic conflict semantics", Spec013B1ProcedureContract),
        ("SPEC013 B1 verification and rollback scripts preserve existing data", Spec013B1VerificationAndRollbackContract),
        ("SPEC030 B1 reuses the stock procedure and fences durable photo cleanup", Spec030B1SqlContract),
        ("SPEC030 B2 keeps the web JSON request and adds body-only multipart inventory", Spec030B2HttpContract),
        ("SPEC030 B2 permits photo-free inventory without initializing Blob", Spec030B2PhotoFreeReadDoesNotRequireBlob),
        ("SPEC013 B2 stock detail returns balance and exposes authenticated inventory operation", Spec013B2StockBalanceContract),
        ("SPEC013 B2 stock operation validates input and enforces server-side authorization", Spec013B2StockBalanceAuthorization),
        ("SPEC013 B2 stock operation maps stable errors without exposing database details", Spec013B2StockBalanceErrors)
    ];

    private static void Spec015AdminDtoValidation()
    {
        var validList = new CatalogAdminListRequest { Busqueda = "aceite", Estado = "Todos", Pagina = 1, TamanoPagina = 10 };
        True(ValidateDto(validList).Count == 0, "Valid list body must pass DTO validation");
        var invalidList = new CatalogAdminListRequest { Busqueda = "x", Estado = "Inactivas", Pagina = 0, TamanoPagina = 101 };
        True(ValidateDto(invalidList).Count >= 3, "Status, page and page size must be validated");

        var validCreate = new CatalogAdminSaveRequest { Nombre = "Marca", Estado = true };
        True(ValidateDto(validCreate).Count == 0, "New master must allow active state");
        var invalidCreate = new CatalogAdminSaveRequest { Nombre = "Marca", Estado = false };
        True(ValidateDto(invalidCreate).Any(), "New master cannot be created inactive");
        var invalidConcurrency = new CatalogAdminSaveRequest
        {
            Id = 12, Nombre = "Marca", Estado = true,
            ExpectedLastModifiedAtUtc = new DateTimeOffset(2026, 11, 9, 10, 0, 0, TimeSpan.FromHours(-6))
        };
        True(ValidateDto(invalidConcurrency).Any(), "Expected concurrency timestamp must be UTC");

        var strictJsonRejected = false;
        try
        {
            _ = JsonSerializer.Deserialize<CatalogAdminSaveRequest>("""{"nombre":"Marca","estado":true,"generalCompanyId":""" + Guid.NewGuid() + """}""");
        }
        catch (JsonException) { strictJsonRejected = true; }
        True(strictJsonRejected, "DTO must reject caller-supplied company/user fields");
    }

    private static void Spec017ReferenceDescriptionGroupContract()
    {
        var request = JsonSerializer.Deserialize<CatalogReferenceDescriptionUpdateRequest>(
            """{"codigo":"TBC275","familyId":7,"descripcion":"Descripción actualizada"}""");
        True(request is not null, "Approved body-only request must deserialize");
        True(ValidateDto(request!).Count == 0, "Code, familyId and description must pass validation");
        Equal("TBC275", request!.Codigo);
        Equal(7, request.FamilyId);

        var legacyFieldRejected = false;
        try
        {
            _ = JsonSerializer.Deserialize<CatalogReferenceDescriptionUpdateRequest>(
                """{"productFamilyId":12,"descripcion":"Descripción actualizada"}""");
        }
        catch (JsonException) { legacyFieldRejected = true; }
        True(legacyFieldRejected, "Old ProductFamilyId body must not be accepted by the new contract");
    }

    private static void Spec020ExportContract()
    {
        var valid = new CatalogExportRequest
        {
            ModoConsulta = "filtros", Texto = string.Empty, FamilyId = 8, BrandId = 4,
            SoloVariasOpciones = true, SoloConCosto = false, Activo = true
        };
        True(ValidateDto(valid).Count == 0, "Export request with effective filters must pass validation");

        var strictJsonRejected = false;
        try
        {
            _ = JsonSerializer.Deserialize<CatalogExportRequest>(
                "{\"modoConsulta\":\"filtros\",\"texto\":\"\",\"soloVariasOpciones\":false,\"soloConCosto\":false,\"activo\":true,\"pagina\":1,\"userId\":\"" + Guid.NewGuid() + "\"}");
        }
        catch (JsonException) { strictJsonRejected = true; }
        True(strictJsonRejected, "Export DTO must reject pagination and caller-supplied identity fields");
        True(ValidateDto(new CatalogExportRequest
        {
            ModoConsulta = "texto", Texto = "  ", SoloVariasOpciones = false, SoloConCosto = false, Activo = true
        }).Any(), "Text mode must require a term");

        using var host = new HinebaCatalogHttpHarness();
        using var response = host.Client.PostAsJsonAsync("/api/hineba/catalogo/exportar", new
        {
            modoConsulta = "filtros", texto = "", familyId = 8, brandId = 4,
            soloVariasOpciones = true, soloConCosto = false, activo = true
        }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.OK, response.StatusCode);
        Equal(1, host.Repository.ExportCalls);
        Equal(UserA, host.Repository.LastUserId);
        Equal(HinebaApplication, host.Repository.LastApplicationId);
        Equal("filtros", host.Repository.LastExportRequest?.ModoConsulta);
        using var body = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        Equal(1, body.RootElement.GetProperty("totalReferencias").GetInt32());
        var row = body.RootElement.GetProperty("filas")[0];
        Equal("0121-1/4-18", row.GetProperty("cveProd").GetString());
        Equal(0m, row.GetProperty("cantDetalle").GetDecimal());
        Equal(9.59m, row.GetProperty("costoEntr").GetDecimal());
        Equal("SINAPULSE", row.GetProperty("cveTial").GetString());
        Equal(JsonValueKind.Null, row.GetProperty("cseProd").ValueKind);

        using var query = host.Client.PostAsJsonAsync("/api/hineba/catalogo/exportar?pagina=1", new
        { modoConsulta = "filtros", texto = "", soloVariasOpciones = false, soloConCosto = false, activo = true }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.BadRequest, query.StatusCode);

        using var forbiddenHost = new HinebaCatalogHttpHarness();
        forbiddenHost.Repository.Allowed = false;
        using var forbidden = forbiddenHost.Client.PostAsJsonAsync("/api/hineba/catalogo/exportar", new
        { modoConsulta = "filtros", texto = "", soloVariasOpciones = false, soloConCosto = false, activo = true }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var swagger = JsonDocument.Parse(host.Client.GetStringAsync("/swagger/RAG-INVENTORY/swagger.json").GetAwaiter().GetResult());
        var paths = swagger.RootElement.GetProperty("paths");
        True(paths.TryGetProperty("/api/hineba/catalogo/exportar", out var exportPath), "Export must be in RAG-INVENTORY");
        Equal("exportarCatalogo", exportPath.GetProperty("post").GetProperty("operationId").GetString());
        var schema = swagger.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("CatalogExportRequest");
        Equal(false, schema.GetProperty("additionalProperties").GetBoolean());
        var properties = schema.GetProperty("properties");
        False(properties.TryGetProperty("pagina", out _), "Export body cannot contain pagination");
        False(properties.TryGetProperty("userId", out _), "Export body cannot contain identity");

        var sql = File.ReadAllText(Path.GetFullPath(Path.Combine(HinebaRoot(), "specs", "020-exportacion-catalogo-excel", "sql", "001_catalog_export.sql")));
        Contains("CREATE OR ALTER PROCEDURE [INVENTORY].[Catalog_Export]", sql);
        Contains("ORDER BY f.ProductId", sql);
        Contains("CAST(SUM(firstRow.CantidadDetalle) AS decimal(18,4)) AS CantDetalle", sql);
        Contains("CAST(NULL AS nvarchar(100)) AS CseProd", sql);
        False(sql.Contains("UPDATE INVENTORY.", StringComparison.OrdinalIgnoreCase), "Export reader must not modify catalog data");
    }

    private static void Spec017GeneralQuantityHeaderContract()
    {
        var scriptPath = Path.GetFullPath(Path.Combine(HinebaRoot(), "specs", "017-cantidad-cabecera-catalogo",
            "sql", "004_reference_detail_group_general_quantity.sql"));
        var script = File.ReadAllText(scriptPath);
        Contains("COUNT(GeneralQuantity)=COUNT_BIG(*)", script);
        Contains("MIN(GeneralQuantity)=MAX(GeneralQuantity)", script);
        Contains("CHARINDEX(N'COUNT(GeneralQuantity)=COUNT_BIG(*)', @Definition)", script);
        Contains("@GroupGeneralQuantity AS GeneralQuantity", script);
        Contains("SELECT DISTINCT pf.ProductFamilyId,pf.GeneralQuantity", script);
        False(script.Contains("COUNT(DISTINCT ProductFamilyId)=1 THEN MAX(GeneralQuantity)", StringComparison.Ordinal),
            "GeneralQuantity must not be gated by the ProductFamilyId uniqueness rule");
        var groupStart = script.IndexOf("DECLARE @GroupGeneralQuantity", StringComparison.Ordinal);
        var groupEnd = script.IndexOf("/* No suma ni elige", groupStart, StringComparison.Ordinal);
        True(groupStart >= 0 && groupEnd > groupStart, "The script must calculate group quantity independently from filtered options");
        var groupQuery = script[groupStart..groupEnd];
        Contains("CONVERT(varbinary(200),p.PartCode)", groupQuery);
        Contains("CONVERT(varbinary(1000),p.Description)", groupQuery);
        False(groupQuery.Contains("p.IsActive", StringComparison.Ordinal), "Inactive children must participate in the group invariant");
        var repositoryPath = Path.Combine(ProjectRoot(), "Mantarraya.Auth.Api", "Data", "HinebaCatalogRepository.cs");
        Contains("header.GeneralQuantity", File.ReadAllText(repositoryPath));

        using var host = new HinebaCatalogHttpHarness();
        host.Repository.ReferenceProductFamilyId = null;
        host.Repository.ReferenceGeneralQuantity = 5.25m;
        using var detail = host.Client.PostAsJsonAsync("/api/hineba/catalogo/referencias/detalle", new
        { codigo = "TBC275", descripcion = "Referencia", alcance = "referencia" }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.OK, detail.StatusCode);
        using var body = JsonDocument.Parse(detail.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        Equal(5.25m, body.RootElement.GetProperty("generalQuantity").GetDecimal());
        Equal(JsonValueKind.Null, body.RootElement.GetProperty("productFamilyId").ValueKind);
    }

    private static void Spec021ClassAndDecimalScripts()
    {
        var spec = Path.Combine(HinebaRoot(), "specs", "021-alphabot-alphaenvia-cantidadclase");
        var schema = File.ReadAllText(Path.Combine(spec, "sql", "001_schema.sql"));
        var bi = File.ReadAllText(Path.Combine(spec, "sql", "002_bi_procedures.sql"));
        var catalog = File.ReadAllText(Path.Combine(spec, "sql", "003_catalog_readers.sql"));
        Contains("ADD Clase nvarchar(100) NULL", schema);
        Contains("ALTER COLUMN GeneralQuantity decimal(18,8) NULL", schema);
        Contains("Propiedades <> 7", bi);
        Contains("TipoClase <> 1", bi);
        Contains("destino.Clase", bi);
        Contains("#BiFamilyResolution", bi);
        Contains("@Conflictivas", bi);
        Contains("GeneralQuantity decimal(18,8) NULL", catalog);
        Contains("SPEC017-T012-GROUP-GENERAL-QUANTITY", catalog);
        Contains("SPEC021-B1-GROUP-GENERAL-QUANTITY", catalog);
        Contains("ALTER TABLE #Groups ADD GeneralQuantity int NULL;", catalog);
        Contains("GeneralQuantity,GeneralQuantity", catalog);
        Contains("@LegacyMarkerPosition > 0", catalog);
        Contains("CAST(MAX(cls.Clase) AS nvarchar(100)) AS CseProd", catalog);
        Contains("GROUP BY CONVERT(varbinary(512),Codigo)", catalog);
        var botProduct = File.ReadAllText(Path.Combine(HinebaRoot(), "AlphaBot", "AlphaBot", "Services", "AlphaBiHtmlParser.cs"));
        Contains("string Clase", botProduct);
        Contains("Append(product.Clase)", botProduct);
    }

    private static void Spec017ClosedHeaderSearchContract()
    {
        var baselinePath = Path.GetFullPath(Path.Combine(HinebaRoot(), "specs", "006-catalogo-real",
            "sql", "008_catalog_search_modes.sql"));
        var baseline = File.ReadAllText(baselinePath);
        Contains("CodeBytes,DescBytes,Codigo,Descripcion,TotalOpciones,TotalMarcas", baseline);
        Contains("SELECT Codigo,Descripcion,TotalOpciones,TotalMarcas", baseline);
        Contains("SELECT ROW_NUMBER() OVER(ORDER BY CodeBytes,DescBytes) AS Rn,", baseline);

        var scriptPath = Path.GetFullPath(Path.Combine(HinebaRoot(), "specs", "017-cantidad-cabecera-catalogo",
            "sql", "005_catalog_search_group_general_quantity.sql"));
        var script = File.ReadAllText(scriptPath);
        Contains("INVENTORY.Catalog_Search", script);
        Contains("ALTER TABLE #Groups ADD GeneralQuantity int NULL", script);
        Contains("COUNT(GeneralQuantity) = COUNT_BIG(*)", script);
        Contains("MIN(GeneralQuantity) = MAX(GeneralQuantity)", script);
        Contains("SELECT Codigo,Descripcion,TotalOpciones,TotalMarcas,GeneralQuantity", script);
        Contains("@ResultAnchor nvarchar(200) = N'SELECT Codigo,Descripcion,TotalOpciones,TotalMarcas'", script);
        Contains("CONVERT(varbinary(200), p.PartCode) = g.CodeBytes", script);
        Contains("CONVERT(varbinary(1000), p.Description) = g.DescBytes", script);
        False(script.Contains("p.IsActive", StringComparison.Ordinal),
            "The group invariant must include inactive products and ignore display filters");

        var contracts = File.ReadAllText(Path.Combine(ProjectRoot(), "Mantarraya.Auth.Api", "Models", "HinebaCatalog", "CatalogContracts.cs"));
        Contains("JsonPropertyName(\"generalQuantity\")] decimal? GeneralQuantity", contracts);
        var templatePath = Path.GetFullPath(Path.Combine(HinebaRoot(), "PlataformaWeb", "src", "app",
            "features", "consulta-catalogo", "pages", "consulta-catalogo-page", "consulta-catalogo-page.component.html"));
        Contains("{{ group.generalQuantity ?? '—' }}", File.ReadAllText(templatePath));
    }

    private static List<ValidationResult> ValidateDto(object instance)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(instance, new ValidationContext(instance), results, validateAllProperties: true);
        return results;
    }

    private static void Spec015AdminResponseMapping()
    {
        var header = new CatalogAdminPageHeader(19, 15, 4, 11);
        var rows = new[]
        {
            new CatalogAdminEntryRow(108, "Marca A", null, 3, true, null, 11),
            new CatalogAdminEntryRow(109, "Marca B", "desc", 0, false,
                new DateTime(2026, 11, 9, 15, 30, 0, DateTimeKind.Unspecified), 11)
        };
        var response = CatalogAdminMapper.Map(header, rows, 2, 5);
        True(response.TotalFiltrado == 11, "Filtered total must remain independent of current page");
        True(response.TotalPaginas == 3, "Page count must reflect filtered total");
        True(response.Pagina == 2, "Current page must be preserved");
        True(response.RangoInicio == 6, "Range start must be one-based");
        True(response.RangoFin == 7, "Range end must reflect rows returned");
        True(response.Items[0].Estado == "Activa", "Active database flag must map to existing state label");
        True(response.Items[0].UltimaModificacionUtc is null, "Legacy NULL timestamp must stay null");
        True(response.Items[1].UltimaModificacionUtc!.Value.Offset == TimeSpan.Zero, "Database timestamps must serialize as UTC");
        True(response.Resumen.Total == 19, "Global totals must map without pagination/filtering");
    }

    private static void Spec015SqlErrorMapping()
    {
        var invalid = HinebaCatalogSqlErrorMapper.Map(51030);
        True(invalid?.StatusCode == 400 && invalid.Code == "INVALID_REQUEST", "51030 must map to 400 validation error");
        var denied = HinebaCatalogSqlErrorMapper.Map(51032);
        True(denied?.StatusCode == 403 && denied.Code == "FORBIDDEN", "51032 must map to 403 authorization error");
        var missing = HinebaCatalogSqlErrorMapper.Map(51031);
        True(missing?.StatusCode == 404 && missing.Code == "NOT_FOUND", "51031 must map to 404 missing record");
        var conflict = HinebaCatalogSqlErrorMapper.Map(51036);
        True(conflict?.StatusCode == 409 && conflict.Code == "CONFLICT", "51036 must map to 409 duplicate conflict");
        True(!invalid!.Message.Contains("51030", StringComparison.Ordinal), "Public error must not expose SQL error numbers");
        True(HinebaCatalogSqlErrorMapper.Map(51099) is null, "Unknown SQL error must remain unmapped");
    }

    private static void Spec027MobileRepositoryGuards()
    {
        // Invalid syntax fails before opening a connection. A read must reach this
        // boundary; returning null would reproduce the premature mobile 403.
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Sql:ConnectionString"] = "InvalidCatalogRegressionKey=value"
        }).Build();
        var repository = new HinebaCatalogRepository(config,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<HinebaCatalogRepository>.Instance);
        var detail = new CatalogReferenceDetailRequest
        {
            Codigo = "REF-027", Descripcion = "Producto de prueba", Alcance = "referencia"
        };
        var reads = new Func<Task>[]
        {
            async () => { await repository.SearchAsync(UserA, HinebaAppApplication, ValidRequest().ToModel(), default); },
            async () => { await repository.GetRecentSearchesAsync(UserA, HinebaAppApplication, default); },
            async () => { await repository.GetReferenceDetailAsync(UserA, HinebaAppApplication, detail, default); }
        };
        foreach (var read in reads)
        {
            var reachedSqlBoundary = false;
            try { read().GetAwaiter().GetResult(); }
            catch (ArgumentException) { reachedSqlBoundary = true; }
            True(reachedSqlBoundary, "Mobile read must reach SQL authorization, not return a premature denial.");
        }
        var export = repository.ExportAsync(UserA, HinebaAppApplication, new CatalogExportRequest(), default)
            .GetAwaiter().GetResult();
        True(export is null, "Mobile export must be denied before attempting a SQL connection.");
    }

    private static void Spec027ExternalProductReadRoutes()
    {
        // Exercise the exact application identity used by HinebaApp, not a synthetic consumer.
        var externalApplication = HinebaAppApplication;
        using var host = new HinebaCatalogHttpHarness(applicationId: externalApplication);
        using var search = host.PostSearch(ValidRequest());
        Equal(HttpStatusCode.OK, search.StatusCode);
        Equal(externalApplication, host.Repository.LastApplicationId);

        using var recent = host.Client.GetAsync("/api/hineba/catalogo/busquedas-recientes").GetAwaiter().GetResult();
        Equal(HttpStatusCode.OK, recent.StatusCode);
        Equal(externalApplication, host.Repository.LastApplicationId);

        using var detail = host.Client.PostAsJsonAsync("/api/hineba/catalogo/referencias/detalle", new
        {
            codigo = "REF-027", descripcion = "Producto de prueba", alcance = "referencia"
        }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.OK, detail.StatusCode);
        Equal(externalApplication, host.Repository.LastApplicationId);

        using var export = host.Client.PostAsJsonAsync("/api/hineba/catalogo/exportar", new
        {
            modoConsulta = "filtros", texto = "", soloVariasOpciones = false,
            soloConCosto = false, activo = true
        }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.Forbidden, export.StatusCode);
        Equal(1, host.Repository.ExportCalls);

        var source = File.ReadAllText(Path.Combine(ProjectRoot(), "Mantarraya.Auth.Api", "Data", "HinebaCatalogRepository.cs"));
        False(source.Contains("ProductReadAuthorizationSql", StringComparison.Ordinal)
            || source.Contains("HasProductReadAccessAsync", StringComparison.Ordinal),
            "Product read routes must not repeat screen authorization in the API.");
        True(source.Contains("GeneralCompanyId = (Guid?)null", StringComparison.Ordinal),
            "Read methods must leave company selection to the stored procedures.");
        True(source.Contains("ApplicationId = applicationId", StringComparison.Ordinal),
            "Read methods must forward the authenticated application ID.");
        True(source.Contains("IsHinebaApplication(applicationId) && request.Alcance == \"resultado\"", StringComparison.Ordinal),
            "Only HINEBA may receive the existing edit capability flag.");

        host.Repository.OperationFailure = new HinebaCatalogOperationException("FORBIDDEN", "No tiene permiso.", 403);
        using var deniedSearch = host.PostSearch(ValidRequest());
        Equal(HttpStatusCode.Forbidden, deniedSearch.StatusCode);
        using var deniedRecent = host.Client.GetAsync("/api/hineba/catalogo/busquedas-recientes").GetAwaiter().GetResult();
        Equal(HttpStatusCode.Forbidden, deniedRecent.StatusCode);
        using var deniedDetail = host.Client.PostAsJsonAsync("/api/hineba/catalogo/referencias/detalle", new
        {
            codigo = "REF-027", descripcion = "Producto de prueba", alcance = "referencia"
        }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.Forbidden, deniedDetail.StatusCode);
    }

    private static void Spec027AuthorizationErrorMapping()
    {
        foreach (var number in new[] { 50883, 50884, 50885, 50886 })
        {
            var denied = HinebaCatalogSqlErrorMapper.Map(number);
            True(denied?.StatusCode == 403 && denied.Code == "FORBIDDEN",
                $"SQL authorization error {number} must map to generic 403.");
            False(denied!.Message.Contains(number.ToString(), StringComparison.Ordinal),
                "Public response must not reveal SQL error numbers.");
        }
        True(HinebaCatalogSqlErrorMapper.Map(50899) is null,
            "Unclassified SQL errors must stay on the availability path.");
    }

    private static void Spec027SqlPatchScope()
    {
        var specRoot = Path.GetFullPath(Path.Combine(HinebaRoot(), "specs", "027-catalogo-multiempresa"));
        var installer = File.ReadAllText(Path.Combine(specRoot, "sql", "001_catalog_application_scope.sql"));
        var rollback = File.ReadAllText(Path.Combine(specRoot, "sql", "002_rollback_catalog_application_scope.sql"));
        var removeScreenGate = File.ReadAllText(Path.Combine(specRoot, "sql", "003_remove_product_screen_endpoint_gate.sql"));
        var restoreScreenGate = File.ReadAllText(Path.Combine(specRoot, "sql", "004_restore_product_screen_endpoint_gate.sql"));
        foreach (var script in new[] { installer, rollback, removeScreenGate, restoreScreenGate })
        {
            True(script.Contains("Catalog_Search", StringComparison.Ordinal), "Patch must include Catalog_Search.");
            True(script.Contains("Catalog_GetRecentSearches", StringComparison.Ordinal), "Patch must include recent searches.");
            True(script.Contains("Catalog_GetReferenceDetail", StringComparison.Ordinal), "Patch must include reference detail.");
            False(script.Contains("Catalog_Export", StringComparison.Ordinal), "Export must remain outside this change.");
            False(script.Contains("ALPHA_INVENTARIO_BI_STAGING", StringComparison.Ordinal),
                "The three read SP patch must not modify export staging projection.");
            False(script.Contains("SPEC027-HINEBA-STAGING-GUARD", StringComparison.Ordinal),
                "Search idempotency must not depend on a nonexistent staging projection.");
        }
        Contains("SPEC027-SCREEN-GATE-REMOVED-SEARCH", removeScreenGate);
        Contains("SPEC027-SCREEN-GATE-REMOVED-RECENT", removeScreenGate);
        Contains("SPEC027-SCREEN-GATE-REMOVED-DETAIL", removeScreenGate);
        Contains("CompanyMappingCount", removeScreenGate);
        Contains("JOIN security.UserRoles ur ON ur.UserId=u.Id AND ur.ApplicationId=@ApplicationId", removeScreenGate);
        Contains("Usuario no autorizado para la aplicacion.", removeScreenGate);
        Contains("50885", removeScreenGate);
        Contains("ConsultaCatalogo", restoreScreenGate);
    }

    private static void Spec016AdminListingAuthorization()
    {
        var request = new { busqueda = (string?)null, estado = "Todos", pagina = 1, tamanoPagina = 10 };
        using var sales = new HinebaCatalogHttpHarness(role: "HINVENTAS");
        using var brandsDenied = sales.Client.PostAsJsonAsync("/api/hineba/catalogo/marcas/administracion/consultar", request).GetAwaiter().GetResult();
        using var familiesDenied = sales.Client.PostAsJsonAsync("/api/hineba/catalogo/familias/administracion/consultar", request).GetAwaiter().GetResult();
        Equal(HttpStatusCode.Forbidden, brandsDenied.StatusCode);
        Equal(HttpStatusCode.Forbidden, familiesDenied.StatusCode);
        Equal(0, sales.Repository.AdminListCalls);

        using var admin = new HinebaCatalogHttpHarness(role: "HINADMIN");
        using var brandsAllowed = admin.Client.PostAsJsonAsync("/api/hineba/catalogo/marcas/administracion/consultar", request).GetAwaiter().GetResult();
        using var familiesAllowed = admin.Client.PostAsJsonAsync("/api/hineba/catalogo/familias/administracion/consultar", request).GetAwaiter().GetResult();
        Equal(HttpStatusCode.OK, brandsAllowed.StatusCode);
        Equal(HttpStatusCode.OK, familiesAllowed.StatusCode);
        Equal(2, admin.Repository.AdminListCalls);
    }

    private static void Spec013B1MigrationContract()
    {
        var sql = ReadSpec013Sql("001_stock_movement_idempotency.sql");
        Contains("INVENTORY.StockBalances", sql);
        Contains("INVENTORY.Products", sql);
        Contains("OnHandQuantity", sql);
        Contains("StockBalances no tiene la PK esperada", sql);
        Contains("ActorUserId uniqueidentifier NULL", sql);
        Contains("OperationId uniqueidentifier NULL", sql);
        Contains("OperationPayloadHash binary(32) NULL", sql);
        Contains("CREATE UNIQUE NONCLUSTERED INDEX UX_InventoryStockMovements_Company_Operation", sql);
        Contains("WHERE OperationId IS NOT NULL", sql);
        Contains("FOREIGN KEY (ActorUserId) REFERENCES security.Users(Id)", sql);
        Contains("HAVING COUNT_BIG(*) > 1", sql);
        Contains("@Found bit OUTPUT", sql);
        Contains("@Found=@DuplicateOperations OUTPUT", sql);
        Contains("@Found=@OrphanActors OUTPUT", sql);
        Contains("EXEC sys.sp_executesql", sql);
        Contains("FOREIGN KEY (ActorUserId) REFERENCES security.Users(Id)", sql);
        Contains("CREATE UNIQUE NONCLUSTERED INDEX UX_InventoryStockMovements_Company_Operation", sql);
        Contains("TYPE_NAME(c.user_type_id)", sql);
        True(!sql.Contains("DROP COLUMN", StringComparison.OrdinalIgnoreCase), "Migration must not drop columns");
        True(!sql.Contains("DELETE FROM INVENTORY.StockMovements", StringComparison.OrdinalIgnoreCase), "Migration must preserve movement history");
    }

    private static void Spec013B1ProcedureContract()
    {
        var sql = ReadSpec013Sql("002_catalog_stock_balance.sql");
        Contains("COALESCE(sb.OnHandQuantity,CONVERT(decimal(18,4),0)) AS OnHandQuantity", sql);
        Contains("CREATE OR ALTER PROCEDURE [INVENTORY].[Catalog_SetStockBalance]", sql);
        Contains("@ExpectedOnHandQuantity decimal(18,4)", sql);
        Contains("@TargetOnHandQuantity decimal(18,4)", sql);
        Contains("HASHBYTES('SHA2_256'", sql);
        Contains("@LockOwner=N'Transaction'", sql);
        Contains("51130", sql);
        Contains("51131", sql);
        Contains("WITH (UPDLOCK,HOLDLOCK)", sql);
        Contains("IF @CurrentQuantity<>@ExpectedOnHandQuantity", sql);
        Contains("BEGIN TRANSACTION", sql);
        Contains("ROLLBACK TRANSACTION", sql);
        Contains("MANUAL_ENTRY", sql);
        Contains("MANUAL_EXIT", sql);
        Contains("N'Actualizacion de Inventario desde pantalla Consulta del catalogo'", sql);
        Contains("ActorUserId,OperationId,OperationPayloadHash", sql);
        Contains("SELECT CONVERT(varchar(10),'REPLAY') AS Outcome", sql);
        Contains("SELECT CONVERT(varchar(10),'NO_OP') AS Outcome", sql);
        True(sql.IndexOf("sp_getapplock", StringComparison.Ordinal) < sql.IndexOf("SELECT @ExistingHash", StringComparison.Ordinal), "Operation lock must precede idempotency lookup");
        True(sql.IndexOf("51130", StringComparison.Ordinal) < sql.IndexOf("IF @CurrentQuantity<>@ExpectedOnHandQuantity", StringComparison.Ordinal), "Idempotency replay/conflict must be checked before stale balance");
    }

    private static void Spec013B1VerificationAndRollbackContract()
    {
        var verify = ReadSpec013Sql("003_verify_catalog_stock_balance.sql");
        var rollback = ReadSpec013Sql("004_rollback_stock_movement_idempotency.sql");
        True(!System.Text.RegularExpressions.Regex.IsMatch(verify, @"(?im)^\s*(INSERT|UPDATE|DELETE|MERGE|ALTER|CREATE|DROP|EXEC)\b"), "Verification script must be read-only");
        Contains("Duplicate operation keys", verify);
        Contains("Invalid idempotency rows", verify);
        Contains("Catalog_SetStockBalance", verify);
        Contains("DROP INDEX UX_InventoryStockMovements_Company_Operation", rollback);
        Contains("DROP CONSTRAINT FK_InventoryStockMovements_ActorUser", rollback);
        True(!rollback.Contains("DROP COLUMN", StringComparison.OrdinalIgnoreCase), "Rollback must preserve added data columns and their values");
        True(!rollback.Contains("DELETE FROM", StringComparison.OrdinalIgnoreCase), "Rollback must not delete movement rows");
    }

    private static void Spec030B1SqlContract()
    {
        var migrationRoot = Path.Combine(HinebaRoot(), "Database", "Scripts", "Migrations");
        var preflight = File.ReadAllText(Path.Combine(migrationRoot, "20261120_spec030_001_preflight.sql"));
        var schema = File.ReadAllText(Path.Combine(migrationRoot, "20261120_spec030_002_schema.sql"));
        var permissions = File.ReadAllText(Path.Combine(migrationRoot, "20261120_spec030_003_mobile_routes_hinalmacen.sql"));
        var procedure = File.ReadAllText(Path.Combine(migrationRoot, "20261120_spec030_004_catalog_set_stock_balance_mobile.sql"));
        var verification = File.ReadAllText(Path.Combine(migrationRoot, "20261120_spec030_005_verification.sql"));
        var rollback = File.ReadAllText(Path.Combine(migrationRoot, "20261120_spec030_900_rollback.sql"));

        Contains("PRECHECK_READ_ONLY", preflight);
        Contains("DECLARE @ExpectedServerName sysname = N'sql-mantarraya'", preflight);
        Contains("@ActualServerName <> @ExpectedServerName", preflight);
        False(preflight.Contains("complete y confirme", StringComparison.OrdinalIgnoreCase),
            "The executable script must target the SQL instance documented by the project");
        Contains("INVENTORY.HinebaProductImages", schema);
        Contains("UX_HinebaMobileStockOperations_OpenProduct", schema);
        Contains("CREATE OR ALTER PROCEDURE [INVENTORY].[Catalog_SetStockBalance]", procedure);
        Contains("@MobileAction varchar(24) = NULL", procedure);
        Contains("N'Actualizacion desde app. Pendiente de validar'", procedure);
        Contains("N'Actualizacion de Inventario desde pantalla Consulta del catalogo'", procedure);
        Contains("HINALMACEN", permissions);
        Contains("N'productos'", permissions);
        Contains("N'inventario'", permissions);
        Contains("EN_LIMPIEZA", schema);
        Contains("OperationState varchar(32)", schema);
        Contains("@LeaseGeneration bigint = NULL", procedure);
        Contains("AND LeaseGeneration=@LeaseGeneration", procedure);
        Contains("OperationState='EN_LIMPIEZA'", procedure);
        Contains("cleanup-start", procedure);
        Contains("cleanup-complete", procedure);
        Contains("OBJECT_DEFINITION", verification);
        Contains("@LeaseGeneration bigint = NULL", verification);
        Contains("COL_LENGTH(N'INVENTORY.HinebaMobileStockOperations',N'OperationState') < 32", verification);
        Contains("DROP TABLE INVENTORY.HinebaMobileStockOperations", rollback);
        Contains("IF EXISTS (SELECT 1 FROM INVENTORY.HinebaMobileStockOperations)", rollback);
        True(rollback.Contains("OR EXISTS (SELECT 1 FROM INVENTORY.HinebaProductImages)", StringComparison.Ordinal),
            "Rollback must refuse to remove image data");
        True(rollback.Contains("LEGACY_SP_RESTORED", StringComparison.Ordinal),
            "Rollback must restore the existing web SP before dropping empty SPEC030 tables");
    }

    private static void Spec030B2HttpContract()
    {
        using var host = new HinebaCatalogHttpHarness();
        using var web = host.Client.PostAsJsonAsync("/api/hineba/catalogo/existencias/ajustar", new
        {
            productId = 42, expectedOnHandQuantity = 7.25m,
            targetOnHandQuantity = 8.25m, operationId = Guid.NewGuid()
        }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.OK, web.StatusCode);
        Equal(1, host.Repository.StockBalanceUpdateCalls);

        using var mobileHost = new HinebaCatalogHttpHarness(applicationId: HinebaAppApplication, role: "HINALMACEN");
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("status"), "action");
        form.Add(new StringContent(Guid.NewGuid().ToString("D")), "operationId");
        using var status = mobileHost.Client.PostAsync("/api/hineba/catalogo/existencias/ajustar", form).GetAwaiter().GetResult();
        Equal(HttpStatusCode.OK, status.StatusCode);
        Equal("status", mobileHost.MobileService.LastRequest?.Action);
        Equal(HinebaCatalogContractTests.UserA, mobileHost.MobileService.LastUserId);
        Equal(HinebaAppApplication, mobileHost.MobileService.LastApplicationId);

        using var saveForm = new MultipartFormDataContent();
        saveForm.Add(new StringContent("save"), "action");
        saveForm.Add(new StringContent(Guid.NewGuid().ToString("D")), "operationId");
        saveForm.Add(new StringContent("42"), "productId");
        saveForm.Add(new StringContent("7.25"), "expectedOnHandQuantity");
        saveForm.Add(new StringContent("8.25"), "targetOnHandQuantity");
        var photo = new ByteArrayContent([0xff, 0xd8, 0xff, 0xd9]);
        photo.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
        saveForm.Add(photo, "photo", "inventory.jpg");
        using var saved = mobileHost.Client.PostAsync("/api/hineba/catalogo/existencias/ajustar", saveForm).GetAwaiter().GetResult();
        Equal(HttpStatusCode.OK, saved.StatusCode);
        Equal("save", mobileHost.MobileService.LastRequest?.Action);
        Equal(true, mobileHost.MobileService.LastRequest?.Photo is not null);

        using var urlParameters = host.Client.PostAsync("/api/hineba/catalogo/existencias/ajustar?productId=42", new MultipartFormDataContent()).GetAwaiter().GetResult();
        Equal(HttpStatusCode.BadRequest, urlParameters.StatusCode);

        using var swagger = JsonDocument.Parse(host.Client.GetStringAsync("/swagger/RAG-INVENTORY/swagger.json").GetAwaiter().GetResult());
        var operation = swagger.RootElement.GetProperty("paths").GetProperty("/api/hineba/catalogo/existencias/ajustar").GetProperty("post");
        var content = operation.GetProperty("requestBody").GetProperty("content");
        True(content.EnumerateObject().First().Name == "multipart/form-data",
            "Swagger must select the mobile multipart contract by default");
        True(content.TryGetProperty("application/json", out _), "The existing web JSON media type must stay documented");
        var formSchema = content.GetProperty("multipart/form-data").GetProperty("schema");
        var formProperties = formSchema.GetProperty("properties");
        True(formProperties.TryGetProperty("photo", out _), "Mobile multipart must include the optional photo field");
        Equal("binary", formProperties.GetProperty("photo").GetProperty("format").GetString());
        False(formProperties.TryGetProperty("userId", out _), "Mobile multipart must not accept caller identity");
        False(formProperties.TryGetProperty("generalCompanyId", out _), "Mobile multipart must not accept caller company");
        var responses = operation.GetProperty("responses");
        var response200 = responses.GetProperty("200").GetProperty("content");
        True(response200.TryGetProperty("application/json", out _), "Inventory responses must document JSON");
        True(response200.TryGetProperty("image/jpeg", out _), "Saved photo reads must document image/jpeg");
        False(response200.TryGetProperty("text/plain", out _), "The inventory contract must not fall back to text/plain");
        True(responses.TryGetProperty("204", out _), "No saved photo must be a documented 204 response");
    }

    private static void Spec030B2PhotoFreeReadDoesNotRequireBlob()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>()).Build();
        var service = new HinebaInventoryMobileService(
            new FakeHinebaCatalogRepository(), new AzureBlobStorageService(configuration));
        var result = service.ExecuteAsync(UserA, HinebaAppApplication,
            new CatalogInventoryMobileRequest { Action = "photo", ProductId = 42 }, CancellationToken.None)
            .GetAwaiter().GetResult();
        Equal(true, result.NoPhoto);
        Equal("NO_PHOTO", result.Response.Outcome);
    }

    private static void Spec013B2StockBalanceContract()
    {
        using var host = new HinebaCatalogHttpHarness();
        using var detail = host.Client.PostAsJsonAsync("/api/hineba/catalogo/referencias/detalle", new
        { codigo = "AB-1", descripcion = "Bomba", alcance = "referencia" }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.OK, detail.StatusCode);
        using var detailBody = JsonDocument.Parse(detail.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        Equal(7m, detailBody.RootElement.GetProperty("opciones")[0].GetProperty("onHandQuantity").GetDecimal());

        var operationId = Guid.NewGuid();
        using var update = host.Client.PostAsJsonAsync("/api/hineba/catalogo/existencias/ajustar", new
        {
            productId = 42, expectedOnHandQuantity = 7.25m, targetOnHandQuantity = 12.5m, operationId
        }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.OK, update.StatusCode);
        Equal(1, host.Repository.StockBalanceUpdateCalls);
        Equal(UserA, host.Repository.LastUserId);
        Equal(HinebaApplication, host.Repository.LastApplicationId);
        Equal(42, host.Repository.LastStockBalanceRequest?.ProductId);
        Equal(7.25m, host.Repository.LastStockBalanceRequest?.ExpectedOnHandQuantity);
        Equal(12.5m, host.Repository.LastStockBalanceRequest?.TargetOnHandQuantity);
        Equal(operationId, host.Repository.LastStockBalanceRequest?.OperationId);
        using var updateBody = JsonDocument.Parse(update.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        Equal(42, updateBody.RootElement.GetProperty("productId").GetInt32());
        Equal(456L, updateBody.RootElement.GetProperty("movementId").GetInt64());
        Equal(12.5m, updateBody.RootElement.GetProperty("onHandQuantity").GetDecimal());
        Equal("MANUAL_ENTRY", updateBody.RootElement.GetProperty("movementType").GetString());
        Equal(5.25m, updateBody.RootElement.GetProperty("quantityChange").GetDecimal());
        Equal(false, updateBody.RootElement.GetProperty("alreadyApplied").GetBoolean());

        var replayRequest = new CatalogStockBalanceUpdateRequest
        {
            ProductId = 42, ExpectedOnHandQuantity = 7.25m, TargetOnHandQuantity = 12.5m, OperationId = operationId
        };
        var replay = CatalogStockBalanceResponseMapper.Map(
            new CatalogStockBalanceUpdateRow("REPLAY", 42, 456, 13), replayRequest);
        Equal(true, replay.AlreadyApplied);
        Equal(13m, replay.OnHandQuantity);
        Equal("MANUAL_ENTRY", replay.MovementType);
        Equal(5.25m, replay.QuantityChange);

        var noOpRequest = new CatalogStockBalanceUpdateRequest
        {
            ProductId = 42, ExpectedOnHandQuantity = 12.5m, TargetOnHandQuantity = 12.5m, OperationId = Guid.NewGuid()
        };
        var noOp = CatalogStockBalanceResponseMapper.Map(
            new CatalogStockBalanceUpdateRow("NO_OP", 42, null, 12.5m), noOpRequest);
        Equal(false, noOp.AlreadyApplied);
        Equal(null, noOp.MovementId);
        Equal(null, noOp.MovementType);
        Equal(0m, noOp.QuantityChange);

        using var swagger = JsonDocument.Parse(host.Client.GetStringAsync("/swagger/RAG-INVENTORY/swagger.json").GetAwaiter().GetResult());
        var operation = swagger.RootElement.GetProperty("paths").GetProperty("/api/hineba/catalogo/existencias/ajustar").GetProperty("post");
        Equal("ajustarExistenciaProducto", operation.GetProperty("operationId").GetString());
        Equal("Bearer", operation.GetProperty("security")[0].EnumerateObject().Single().Name);
    }

    private static void Spec013B2StockBalanceAuthorization()
    {
        using var noToken = new HinebaCatalogHttpHarness();
        noToken.Client.DefaultRequestHeaders.Authorization = null;
        using var unauthorized = noToken.Client.PostAsJsonAsync("/api/hineba/catalogo/existencias/ajustar", ValidStockRequest()).GetAwaiter().GetResult();
        Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Equal(0, noToken.Repository.StockBalanceUpdateCalls);

        using var reader = new HinebaCatalogHttpHarness();
        reader.Repository.AdminAllowed = false;
        using var forbidden = reader.Client.PostAsJsonAsync("/api/hineba/catalogo/existencias/ajustar", ValidStockRequest()).GetAwaiter().GetResult();
        Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Equal(1, reader.Repository.StockBalanceUpdateCalls);

        foreach (var invalid in new object[]
        {
            new { productId = 42, expectedOnHandQuantity = 1.23456m, targetOnHandQuantity = 2, operationId = Guid.NewGuid() },
            new { productId = 42, expectedOnHandQuantity = -1, targetOnHandQuantity = 2, operationId = Guid.NewGuid() },
            new { productId = 42, expectedOnHandQuantity = 1, targetOnHandQuantity = 2, operationId = Guid.Empty }
        })
        {
            using var host = new HinebaCatalogHttpHarness();
            using var response = host.Client.PostAsJsonAsync("/api/hineba/catalogo/existencias/ajustar", invalid).GetAwaiter().GetResult();
            Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Equal(0, host.Repository.StockBalanceUpdateCalls);
        }

        using var callerAuthorityHost = new HinebaCatalogHttpHarness();
        using var callerAuthority = callerAuthorityHost.Client.PostAsJsonAsync("/api/hineba/catalogo/existencias/ajustar", new
        {
            productId = 42, expectedOnHandQuantity = 1, targetOnHandQuantity = 2,
            operationId = Guid.NewGuid(), userId = Guid.NewGuid(), generalCompanyId = Guid.NewGuid(), payloadHash = "client-controlled"
        }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.BadRequest, callerAuthority.StatusCode);
        Equal(0, callerAuthorityHost.Repository.StockBalanceUpdateCalls);

        using var queryHost = new HinebaCatalogHttpHarness();
        using var query = queryHost.Client.PostAsJsonAsync("/api/hineba/catalogo/existencias/ajustar?userId=" + Guid.NewGuid(), ValidStockRequest()).GetAwaiter().GetResult();
        Equal(HttpStatusCode.BadRequest, query.StatusCode);
        Equal(0, queryHost.Repository.StockBalanceUpdateCalls);
    }

    private static void Spec013B2StockBalanceErrors()
    {
        using var conflictHost = new HinebaCatalogHttpHarness();
        conflictHost.Repository.OperationFailure = new HinebaCatalogOperationException("CONFLICT", "El saldo cambió desde la lectura.", 409);
        using var conflict = conflictHost.Client.PostAsJsonAsync("/api/hineba/catalogo/existencias/ajustar", ValidStockRequest()).GetAwaiter().GetResult();
        Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        False(conflict.Content.ReadAsStringAsync().GetAwaiter().GetResult().Contains("sql", StringComparison.OrdinalIgnoreCase),
            "409 must not expose SQL details");

        using var missingHost = new HinebaCatalogHttpHarness();
        missingHost.Repository.OperationFailure = new HinebaCatalogOperationException("NOT_FOUND", "El producto no está disponible.", 404);
        using var missing = missingHost.Client.PostAsJsonAsync("/api/hineba/catalogo/existencias/ajustar", ValidStockRequest()).GetAwaiter().GetResult();
        Equal(HttpStatusCode.NotFound, missing.StatusCode);

        using var unavailableHost = new HinebaCatalogHttpHarness();
        unavailableHost.Repository.ThrowUnavailable = true;
        using var unavailable = unavailableHost.Client.PostAsJsonAsync("/api/hineba/catalogo/existencias/ajustar", ValidStockRequest()).GetAwaiter().GetResult();
        Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        False(unavailable.Content.ReadAsStringAsync().GetAwaiter().GetResult().Contains("database", StringComparison.OrdinalIgnoreCase),
            "503 must not expose database details");
    }

    private static object ValidStockRequest() => new
    {
        productId = 42, expectedOnHandQuantity = 5, targetOnHandQuantity = 7, operationId = Guid.NewGuid()
    };

    private static string ReadSpec013Sql(string fileName)
    {
        return File.ReadAllText(Path.Combine(HinebaRoot(), "specs", "013-movimientos-inventario-admin", "sql", fileName));
    }

    private static void Spec009CreateRoutesContract()
    {
        using var host = new HinebaCatalogHttpHarness();
        using var product = host.Client.PostAsJsonAsync("/api/hineba/catalogo/productos", new
        {
            codigoBusqueda = "ABC-100", descripcionPrincipal = "Descripción", familyId = 12,
            brandId = 88, cost = 125.50m, priceListIds = new[] { 1, 3 }
        }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.Created, product.StatusCode);
        Equal(UserA, host.Repository.LastUserId);
        Equal(HinebaApplication, host.Repository.LastApplicationId);
        Equal(12, host.Repository.LastCreateProductRequest?.FamilyId);
        using var body = JsonDocument.Parse(product.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        Equal(456, body.RootElement.GetProperty("productId").GetInt32());
        Equal(2, body.RootElement.GetProperty("precios").GetArrayLength());

        using var detail = host.Client.PostAsJsonAsync("/api/hineba/catalogo/productos/detalle", new
        { codigoBusqueda = "ABC-100", descripcionPrincipal = "Descripción", brandId = 91, cost = 110.00m }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.Created, detail.StatusCode);
        Equal(1, host.Repository.CreateProductDetailCalls);
        Equal("ABC-100", host.Repository.LastCreateDetailRequest?.CodigoBusqueda);

        using var familyLists = host.Client.PostAsJsonAsync("/api/hineba/catalogo/productos/familias-listas", new { familyId = 12 }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.OK, familyLists.StatusCode);
        Equal(12, host.Repository.LastFamilyId);

        using var swagger = JsonDocument.Parse(host.Client.GetStringAsync("/swagger/RAG-INVENTORY/swagger.json").GetAwaiter().GetResult());
        var paths = swagger.RootElement.GetProperty("paths");
        foreach (var (path, operationId, success) in new[]
        {
            ("/api/hineba/catalogo/productos", "crearProductoCatalogo", "201"),
            ("/api/hineba/catalogo/productos/detalle", "crearDetalleProductoCatalogo", "201"),
            ("/api/hineba/catalogo/productos/familias-listas", "listarFamiliasYListasCatalogo", "200")
        })
        {
            var operation = paths.GetProperty(path).GetProperty("post");
            Equal(operationId, operation.GetProperty("operationId").GetString());
            Equal("Bearer", operation.GetProperty("security")[0].EnumerateObject().Single().Name);
            True(operation.GetProperty("responses").TryGetProperty(success, out _), "Swagger must document successful response");
            True(!operation.TryGetProperty("parameters", out var parameters) || parameters.GetArrayLength() == 0,
                "Routes must not expose URL parameters");
        }
    }

    private static void Spec009CreateValidationContract()
    {
        using var host = new HinebaCatalogHttpHarness();
        foreach (var invalid in new object[]
        {
            new { codigoBusqueda = "", descripcionPrincipal = "D", familyId = 1, brandId = 1, cost = 1m, priceListIds = new[] { 1 } },
            new { codigoBusqueda = "A", descripcionPrincipal = "D", familyId = 1, brandId = 1, cost = 0m, priceListIds = new[] { 1 } },
            new { codigoBusqueda = "A", descripcionPrincipal = "D", familyId = 1, brandId = 1, cost = 1.234m, priceListIds = new[] { 1 } },
            new { codigoBusqueda = "A", descripcionPrincipal = "D", familyId = 1, brandId = 1, cost = 1m, priceListIds = new[] { 1, 1 } },
            new { codigoBusqueda = "A", descripcionPrincipal = "D", familyId = 1, brandId = 1, cost = 1m, priceListIds = Array.Empty<int>() }
        })
        {
            using var response = host.Client.PostAsJsonAsync("/api/hineba/catalogo/productos", invalid).GetAwaiter().GetResult();
            Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var body = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            Equal("INVALID_REQUEST", body.RootElement.GetProperty("codigo").GetString());
        }
        Equal(0, host.Repository.CreateProductCalls);

        using var authority = host.Client.PostAsJsonAsync("/api/hineba/catalogo/productos", new
        {
            codigoBusqueda = "A", descripcionPrincipal = "D", familyId = 1, brandId = 1,
            cost = 1m, priceListIds = new[] { 1 }, generalCompanyId = Guid.NewGuid()
        }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.BadRequest, authority.StatusCode);
        Equal(0, host.Repository.CreateProductCalls);

        using var query = host.Client.PostAsJsonAsync("/api/hineba/catalogo/productos/detalle?productId=123", new
        { codigoBusqueda = "A", descripcionPrincipal = "D", brandId = 1, cost = 1m }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.BadRequest, query.StatusCode);
        Equal(0, host.Repository.CreateProductDetailCalls);

        using var noToken = new HinebaCatalogHttpHarness();
        noToken.Client.DefaultRequestHeaders.Authorization = null;
        using var unauthorized = noToken.Client.PostAsJsonAsync("/api/hineba/catalogo/productos", new
        { codigoBusqueda = "A", descripcionPrincipal = "D", familyId = 1, brandId = 1, cost = 1m, priceListIds = new[] { 1 } }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        using var noAdmin = new HinebaCatalogHttpHarness();
        noAdmin.Repository.AdminAllowed = false;
        using var forbidden = noAdmin.Client.PostAsJsonAsync("/api/hineba/catalogo/productos/detalle", new
        { codigoBusqueda = "A", descripcionPrincipal = "D", brandId = 1, cost = 1m }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var conflictHost = new HinebaCatalogHttpHarness();
        conflictHost.Repository.OperationFailure = new HinebaCatalogOperationException("CONFLICT", "Conflicto", 409);
        using var conflict = conflictHost.Client.PostAsJsonAsync("/api/hineba/catalogo/productos", new
        { codigoBusqueda = "A", descripcionPrincipal = "D", familyId = 1, brandId = 1, cost = 1m, priceListIds = new[] { 1 } }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        using var unavailableHost = new HinebaCatalogHttpHarness();
        unavailableHost.Repository.ThrowUnavailable = true;
        using var unavailable = unavailableHost.Client.PostAsJsonAsync("/api/hineba/catalogo/productos/detalle", new
        { codigoBusqueda = "A", descripcionPrincipal = "D", brandId = 1, cost = 1m }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
    }

    private static void SearchUsesAuthenticatedScope()
    {
        using var host = new HinebaCatalogHttpHarness();
        var request = ValidRequest();
        using var response = host.PostSearch(request);

        Equal(HttpStatusCode.OK, response.StatusCode);
        Equal(UserA, host.Repository.LastUserId);
        Equal(HinebaApplication, host.Repository.LastApplicationId);
        Equal("válvula ", host.Repository.LastRequest?.Texto);
        Equal(4, host.Repository.LastRequest?.FamilyId);
        Equal(null, host.Repository.LastRequest?.BrandId);
        Equal(true, host.Repository.LastRequest?.SoloVariasOpciones);
        Equal(true, host.Repository.LastRequest?.SoloConCosto);
        Equal(true, host.Repository.LastRequest?.Activo);
        Equal(4, host.Repository.LastRequest?.Pagina);
        Equal(25, host.Repository.LastRequest?.TamanoPagina);
        Equal(true, host.Repository.LastRequest?.RegistrarBusqueda);
        Equal("texto", host.Repository.LastRequest?.ModoConsulta);

        using var body = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        var root = body.RootElement;
        Equal(75, root.GetProperty("resumen").GetProperty("productos").GetInt32());
        Equal(4, root.GetProperty("paginacion").GetProperty("pagina").GetInt32());

        using var tabTermHost = new HinebaCatalogHttpHarness();
        using var tabTermResponse = tabTermHost.PostSearch(ValidRequest() with { texto = "\t" });
        Equal(HttpStatusCode.OK, tabTermResponse.StatusCode);
    }

    private static void SearchModesAreExplicitlyForwarded()
    {
        foreach (var mode in new[] { "inicial", "texto", "filtros" })
        {
            using var host = new HinebaCatalogHttpHarness();
            var request = ValidRequest() with
            {
                modoConsulta = mode,
                texto = mode == "texto" ? "válvula" : "texto ignorado",
                familyId = 4,
                registrarBusqueda = mode == "texto"
            };
            using var response = host.PostSearch(request);
            Equal(HttpStatusCode.OK, response.StatusCode);
            Equal(mode, host.Repository.LastRequest?.ModoConsulta);
            using var body = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            Equal(mode, body.RootElement.GetProperty("criteriosAplicados").GetProperty("modoConsulta").GetString());
            Equal(mode == "texto" ? "válvula" : string.Empty,
                body.RootElement.GetProperty("criteriosAplicados").GetProperty("texto").GetString());
        }

        using var invalidHost = new HinebaCatalogHttpHarness();
        using var invalid = invalidHost.PostSearch(ValidRequest() with { modoConsulta = "mixto" });
        Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Equal(0, invalidHost.Repository.SearchCalls);

        using var missingHost = new HinebaCatalogHttpHarness();
        using var missing = missingHost.PostSearch(new
        {
            texto = string.Empty, soloVariasOpciones = false, soloConCosto = false,
            activo = true, pagina = 1, tamanoPagina = 10, registrarBusqueda = false
        });
        Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Equal(0, missingHost.Repository.SearchCalls);

        using var invalidRegistrationHost = new HinebaCatalogHttpHarness();
        using var invalidRegistration = invalidRegistrationHost.PostSearch(
            ValidRequest() with { modoConsulta = "filtros", texto = string.Empty, registrarBusqueda = true });
        Equal(HttpStatusCode.BadRequest, invalidRegistration.StatusCode);
        Equal(0, invalidRegistrationHost.Repository.SearchCalls);
    }

    private static void ActiveSearchCorrectionScriptPreservesScopeAndGuards()
    {
        var scriptPath = Path.GetFullPath(Path.Combine(HinebaRoot(), "specs", "008-baja-logica-producto",
            "sql", "030_catalog_active_search_filter.sql"));
        var script = File.ReadAllText(scriptPath);

        Contains("INVENTORY.Catalog_Search", script);
        Contains("INVENTORY.Catalog_GetReferenceDetail", script);
        Contains("AND (@ModoAplicado<>''filtros'' OR p.IsActive=@Activo)", script);
        Contains("AND p.IsActive=@Activo", script);
        Contains("AND (@Scope=''referencia'' OR p.IsActive=@Activo)", script);
        Contains("@NonProductionConfirmed", script);
        Contains("DB_NAME() <> N'MarVirtualDb'", script);
        Contains("DECLARE @ExpectedParameters TABLE", script);
        Contains("MaxLength", script);
        Contains("<> 12", script);
        Contains("BEGIN TRANSACTION", script);
        False(script.Contains("UPDATE INVENTORY.Products", StringComparison.OrdinalIgnoreCase),
            "The search correction must not mutate product records.");
    }

    private static void InvalidRequestsAreRejected()
    {
        using var host = new HinebaCatalogHttpHarness();
        var oversizedPage = ValidRequest() with { tamanoPagina = 101 };
        using (var response = host.PostSearch(oversizedPage))
            Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Equal(0, host.Repository.SearchCalls);

        using var extraIdentity = host.PostSearch(new
        {
            texto = "bomba",
            familyId = (int?)null,
            brandId = (int?)null,
            soloVariasOpciones = false,
            soloConCosto = false,
            activo = true,
            pagina = 1,
            tamanoPagina = 20,
            registrarBusqueda = false,
            userId = Guid.NewGuid(),
            generalCompanyId = Guid.NewGuid()
        });
        Equal(HttpStatusCode.BadRequest, extraIdentity.StatusCode);
        Equal(0, host.Repository.SearchCalls);

        using var emptyRegisteredTerm = host.PostSearch(ValidRequest() with { modoConsulta = "texto", texto = "  " });
        Equal(HttpStatusCode.BadRequest, emptyRegisteredTerm.StatusCode);
        Equal(0, host.Repository.SearchCalls);

        using var omittedText = host.PostSearch(new
        {
            soloVariasOpciones = false,
            soloConCosto = false,
            activo = true,
            pagina = 1,
            tamanoPagina = 20,
            registrarBusqueda = false
        });
        Equal(HttpStatusCode.BadRequest, omittedText.StatusCode);
        Equal(0, host.Repository.SearchCalls);

        using var blankWithoutRegistration = host.PostSearch(ValidRequest() with { modoConsulta = "filtros", texto = string.Empty, registrarBusqueda = false });
        Equal(HttpStatusCode.OK, blankWithoutRegistration.StatusCode);
        Equal(string.Empty, host.Repository.LastRequest?.Texto);
    }

    private static void AuthorizationStatusCodes()
    {
        using (var noToken = new HinebaCatalogHttpHarness())
        {
            noToken.Client.DefaultRequestHeaders.Authorization = null;
            using var response = noToken.PostSearch(ValidRequest());
            Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Equal(0, noToken.Repository.SearchCalls);
            using var recentResponse = noToken.Client.GetAsync("/api/hineba/catalogo/busquedas-recientes").GetAwaiter().GetResult();
            Equal(HttpStatusCode.Unauthorized, recentResponse.StatusCode);
        }

        using (var denied = new HinebaCatalogHttpHarness())
        {
            denied.Repository.Allowed = false;
            using var response = denied.PostSearch(ValidRequest());
            Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Equal(1, denied.Repository.SearchCalls);
            using var recentResponse = denied.Client.GetAsync("/api/hineba/catalogo/busquedas-recientes").GetAwaiter().GetResult();
            Equal(HttpStatusCode.Forbidden, recentResponse.StatusCode);
        }

        using (var wrongApplication = new HinebaCatalogHttpHarness(applicationId: Guid.NewGuid()))
        {
            using var response = wrongApplication.PostSearch(ValidRequest());
            Equal(HttpStatusCode.OK, response.StatusCode);
            Equal(1, wrongApplication.Repository.SearchCalls);
        }

        using (var unavailable = new HinebaCatalogHttpHarness())
        {
            unavailable.Repository.ThrowUnavailable = true;
            using var response = unavailable.PostSearch(ValidRequest());
            Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            False(body.Contains("sql", StringComparison.OrdinalIgnoreCase), "503 response must not expose database details");
        }

        using (var unavailableRecent = new HinebaCatalogHttpHarness())
        {
            unavailableRecent.Repository.ThrowUnavailable = true;
            using var response = unavailableRecent.Client.GetAsync("/api/hineba/catalogo/busquedas-recientes").GetAwaiter().GetResult();
            Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
    }

    private static void ResultSetProjectionPreservesExactGroups()
    {
        var request = ValidRequest().ToModel();
        var response = CatalogSearchResponseMapper.Map(
            new CatalogSummaryRow(20, 5, 7),
            [new CatalogNamedId(4, "Hidráulica")],
            [new CatalogNamedId(2, "Marca")],
            new CatalogPaginationRow("texto", 1, 20, 2, 1),
            [
                new CatalogGroupRow("Ab-1", "Bomba ", 2, 2, 5.25m),
                new CatalogGroupRow("ab-1", "Bomba ", 1, 1, null)
            ],
            [
                new CatalogFacetRow("Ab-1", "Bomba ", 4, "Hidráulica"),
                new CatalogFacetRow("Ab-1", "Bomba ", 5, "Industrial"),
                new CatalogFacetRow("ab-1", "Bomba ", 4, "Hidráulica")
            ],
            [
                new CatalogFacetRow("Ab-1", "Bomba ", 2, "Marca"),
                new CatalogFacetRow("Ab-1", "Bomba ", 3, "Otra marca"),
                new CatalogFacetRow("ab-1", "Bomba ", 2, "Marca")
            ],
            request);

        Equal(2, response.Resultados.Count);
        Equal("Ab-1", response.Resultados[0].Codigo);
        Equal("Bomba ", response.Resultados[0].Descripcion);
        Equal(2, response.Resultados[0].Familias.Count);
        Equal(2, response.Resultados[0].Marcas.Count);
        Equal(5.25m, response.Resultados[0].GeneralQuantity);
        using var groupJson = JsonDocument.Parse(JsonSerializer.Serialize(response.Resultados[0]));
        Equal(5.25m, groupJson.RootElement.GetProperty("generalQuantity").GetDecimal());
        Equal("ab-1", response.Resultados[1].Codigo);
        Equal(1, response.Resultados[1].Familias.Count);
        Equal(1, response.Resultados[1].Marcas.Count);
        using var nullGroupJson = JsonDocument.Parse(JsonSerializer.Serialize(response.Resultados[1]));
        Equal(JsonValueKind.Null, nullGroupJson.RootElement.GetProperty("generalQuantity").ValueKind);
        Equal(null, response.Resultados[1].GeneralQuantity);
    }

    private static void RecentSearchesAndSwaggerContract()
    {
        using var host = new HinebaCatalogHttpHarness();
        using var recentResponse = host.Client.GetAsync("/api/hineba/catalogo/busquedas-recientes").GetAwaiter().GetResult();
        Equal(HttpStatusCode.OK, recentResponse.StatusCode);
        Equal(UserA, host.Repository.LastUserId);
        Equal(HinebaApplication, host.Repository.LastApplicationId);
        using var recentBody = JsonDocument.Parse(recentResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        Equal(10, recentBody.RootElement.GetArrayLength());
        Contains("Zulema", recentBody.RootElement[0].GetProperty("texto").GetString()!);
        Equal(TimeSpan.Zero, DateTimeOffset.Parse(
            recentBody.RootElement[0].GetProperty("ultimaBusquedaUtc").GetString()!).Offset);

        var userB = Guid.Parse("E009A129-5919-4686-9E0E-7DD6BD0C3404");
        using var secondUser = new HinebaCatalogHttpHarness(userId: userB);
        using var secondUserResponse = secondUser.Client.GetAsync("/api/hineba/catalogo/busquedas-recientes").GetAwaiter().GetResult();
        using var secondUserBody = JsonDocument.Parse(secondUserResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        Equal(HttpStatusCode.OK, secondUserResponse.StatusCode);
        Equal(userB, secondUser.Repository.LastUserId);
        Equal($"usuario-{userB:D}", secondUserBody.RootElement[0].GetProperty("texto").GetString());

        using var swagger = JsonDocument.Parse(host.Client.GetStringAsync("/swagger/RAG-INVENTORY/swagger.json").GetAwaiter().GetResult());
        var paths = swagger.RootElement.GetProperty("paths");
        True(paths.EnumerateObject().Count() >= 10, "RAG-INVENTORY must retain existing operations and add export");
        True(paths.TryGetProperty("/api/hineba/catalogo/consultar", out var searchPath), "Search operation must be in RAG-INVENTORY");
        Equal(1, searchPath.EnumerateObject().Count());
        Equal("consultarCatalogo", searchPath.GetProperty("post").GetProperty("operationId").GetString());
        True(paths.TryGetProperty("/api/hineba/catalogo/busquedas-recientes", out var recentPath), "Recent operation must be in RAG-INVENTORY");
        Equal(1, recentPath.EnumerateObject().Count());
        Equal("listarBusquedasRecientes", recentPath.GetProperty("get").GetProperty("operationId").GetString());
        foreach (var operation in new[] { searchPath.GetProperty("post"), recentPath.GetProperty("get"),
            paths.GetProperty("/api/hineba/catalogo/referencias/detalle").GetProperty("post"),
            paths.GetProperty("/api/hineba/catalogo/marcas").GetProperty("post"),
            paths.GetProperty("/api/hineba/catalogo/productos/costo").GetProperty("put"),
            paths.GetProperty("/api/hineba/catalogo/productos/marca").GetProperty("put") })
            Equal("Bearer", operation.GetProperty("security")[0].EnumerateObject().Single().Name);
        foreach (var path in new[]
        {
            "/api/hineba/catalogo/referencias/detalle", "/api/hineba/catalogo/marcas",
            "/api/hineba/catalogo/productos/costo", "/api/hineba/catalogo/productos/marca"
        }) True(paths.TryGetProperty(path, out _), $"Existing API document must include {path}");
        var searchRequestSchema = swagger.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("CatalogSearchRequest");
        Equal(false, searchRequestSchema.GetProperty("additionalProperties").GetBoolean());
        var required = searchRequestSchema.GetProperty("required").EnumerateArray().Select(value => value.GetString()).ToHashSet();
        foreach (var field in new[] { "modoConsulta", "texto", "soloVariasOpciones", "soloConCosto", "activo", "pagina", "tamanoPagina", "registrarBusqueda" })
            True(required.Contains(field), $"Contract field {field} must be required");
        Equal(500, searchRequestSchema.GetProperty("properties").GetProperty("texto").GetProperty("maxLength").GetInt32());
        Equal(100, searchRequestSchema.GetProperty("properties").GetProperty("tamanoPagina").GetProperty("maximum").GetInt32());
        var modeValues = searchRequestSchema.GetProperty("properties").GetProperty("modoConsulta").GetProperty("enum")
            .EnumerateArray().Select(value => value.GetString()).ToArray();
        True(modeValues.SequenceEqual(new[] { "inicial", "texto", "filtros" }), "mode enum must be explicit in OpenAPI");

        foreach (var document in new[] { "Auth", "Logs", "RAG-Refacciones", "RAG-TURNNO", "Notifications" })
        {
            using var prior = JsonDocument.Parse(host.Client.GetStringAsync($"/swagger/{document}/swagger.json").GetAwaiter().GetResult());
            True(prior.RootElement.TryGetProperty("paths", out var priorPaths)
                && priorPaths.EnumerateObject().Any(), $"Prior Swagger document {document} must remain available");
        }

        var apiProgram = File.ReadAllText(Path.Combine(ProjectRoot(), "Mantarraya.Auth.Api", "Program.cs"));
        foreach (var document in new[] { "Auth", "Logs", "RAG-Refacciones", "RAG-TURNNO", "Notifications", "RAG-INVENTORY" })
        {
            Contains($"SwaggerDoc(\"{document}\"", apiProgram);
            Contains($"SwaggerEndpoint(\"/swagger/{document}/swagger.json\"", apiProgram);
        }
    }

    private static void Spec007RoutesAndSwaggerContract()
    {
        using var host = new HinebaCatalogHttpHarness();
        using var detail = host.Client.PostAsJsonAsync("/api/hineba/catalogo/referencias/detalle", new
        {
            codigo = "AB-1", descripcion = "Bomba ", alcance = "resultado",
            criterios = new { modoConsulta = "texto", texto = "bomba", familyId = (int?)null,
                brandId = (int?)null, soloVariasOpciones = false, soloConCosto = false, activo = true }
        }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.OK, detail.StatusCode);
        Equal(UserA, host.Repository.LastUserId);
        Equal(HinebaApplication, host.Repository.LastApplicationId);
        Equal("AB-1", host.Repository.LastDetailRequest?.Codigo);
        using var detailBody = JsonDocument.Parse(detail.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        Equal(1, detailBody.RootElement.GetProperty("opciones").GetArrayLength());
        var option = detailBody.RootElement.GetProperty("opciones")[0];
        Equal(42, option.GetProperty("productId").GetInt32());
        Equal(4, option.GetProperty("brandId").GetInt32());
        Equal("Marca", option.GetProperty("nombre").GetString());
        Equal("Bomba ", option.GetProperty("descripcion").GetString());
        Equal(10m, option.GetProperty("cost").GetDecimal());
        True(option.GetProperty("editable").GetBoolean(),
            "HINADMIN detail may advertise editing");
        Equal(0, host.Repository.SearchCalls);

        using var reader = new HinebaCatalogHttpHarness();
        reader.Repository.AdminAllowed = false;
        using var readOnlyDetail = reader.Client.PostAsJsonAsync("/api/hineba/catalogo/referencias/detalle", new
        { codigo = "AB-1", descripcion = "Bomba", alcance = "referencia" }).GetAwaiter().GetResult();
        using var readOnlyBody = JsonDocument.Parse(readOnlyDetail.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        False(readOnlyBody.RootElement.GetProperty("opciones")[0].GetProperty("editable").GetBoolean(),
            "Reference scope and reader roles must be read-only");

        using var brands = host.Client.PostAsJsonAsync("/api/hineba/catalogo/marcas", new { buscar = "Marca" }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.OK, brands.StatusCode);
        Equal("Marca", host.Repository.LastBrandSearch);

        using var cost = host.Client.PutAsJsonAsync("/api/hineba/catalogo/productos/costo", new
        {
            productId = 42, cost = 12.5m, preciosEsperados = new[] { new { priceId = 9, cost = 10m, price = 20m } }
        }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.OK, cost.StatusCode);
        Equal(42, host.Repository.LastProductId);
        Equal(12.5m, host.Repository.LastCostRequest?.Cost);

        using var brand = host.Client.PutAsJsonAsync("/api/hineba/catalogo/productos/marca", new
        { productId = 42, brandId = 4, brandIdEsperado = 3 }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.OK, brand.StatusCode);
        Equal(42, host.Repository.LastProductId);

        using var swagger = JsonDocument.Parse(host.Client.GetStringAsync("/swagger/RAG-INVENTORY/swagger.json").GetAwaiter().GetResult());
        var paths = swagger.RootElement.GetProperty("paths");
        foreach (var (path, method, operationId) in new[]
        {
            ("/api/hineba/catalogo/referencias/detalle", "post", "obtenerDetalleReferencia"),
            ("/api/hineba/catalogo/marcas", "post", "listarMarcasCatalogo"),
            ("/api/hineba/catalogo/productos/costo", "put", "actualizarCostoProducto"),
            ("/api/hineba/catalogo/productos/marca", "put", "actualizarMarcaProducto")
        })
        {
            var operation = paths.GetProperty(path).GetProperty(method);
            Equal(operationId, operation.GetProperty("operationId").GetString());
            Equal("Bearer", operation.GetProperty("security")[0].EnumerateObject().Single().Name);
        }
    }

    private static void Spec007RequestAndAuthorizationContract()
    {
        using var badBodyHost = new HinebaCatalogHttpHarness();
        using var extraIdentity = badBodyHost.Client.PostAsJsonAsync("/api/hineba/catalogo/referencias/detalle", new
        {
            codigo = "AB-1", descripcion = "Bomba", alcance = "referencia", generalCompanyId = Guid.NewGuid()
        }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.BadRequest, extraIdentity.StatusCode);
        Equal(0, badBodyHost.Repository.DetailCalls);

        using var noToken = new HinebaCatalogHttpHarness();
        noToken.Client.DefaultRequestHeaders.Authorization = null;
        using var denied = noToken.Client.PutAsJsonAsync("/api/hineba/catalogo/productos/marca",
            new { productId = 42, brandId = 4, brandIdEsperado = 3 }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Equal(0, noToken.Repository.BrandUpdateCalls);

        using var noAdmin = new HinebaCatalogHttpHarness();
        noAdmin.Repository.AdminAllowed = false;
        using var forbidden = noAdmin.Client.PutAsJsonAsync("/api/hineba/catalogo/productos/costo",
            new { productId = 42, cost = 12.5m, preciosEsperados = new[] { new { priceId = 9, cost = 10m, price = 20m } } }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Equal(1, noAdmin.Repository.CostUpdateCalls);

        using var duplicatePriceHost = new HinebaCatalogHttpHarness();
        using var duplicatePrices = duplicatePriceHost.Client.PutAsJsonAsync("/api/hineba/catalogo/productos/costo",
            new { productId = 42, cost = 12.5m, preciosEsperados = new[]
            {
                new { priceId = 9, cost = 10m, price = 20m },
                new { priceId = 9, cost = 10m, price = 20m }
            } }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.BadRequest, duplicatePrices.StatusCode);
        Equal(0, duplicatePriceHost.Repository.CostUpdateCalls);

        using var bodyAuthorityHost = new HinebaCatalogHttpHarness();
        using var bodyAuthority = bodyAuthorityHost.Client.PutAsJsonAsync("/api/hineba/catalogo/productos/costo",
            new { productId = 42, cost = 12.5m, preciosEsperados = new[] { new { priceId = 9, cost = 10m, price = 20m } },
                generalCompanyId = Guid.NewGuid() }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.BadRequest, bodyAuthority.StatusCode);
        Equal(0, bodyAuthorityHost.Repository.CostUpdateCalls);

        using var queryHost = new HinebaCatalogHttpHarness();
        using var extraQuery = queryHost.Client.PostAsync("/api/hineba/catalogo/marcas?generalCompanyId=" + Guid.NewGuid(), JsonContent.Create(new { buscar = "x" })).GetAwaiter().GetResult();
        Equal(HttpStatusCode.BadRequest, extraQuery.StatusCode);
        Equal(0, queryHost.Repository.BrandListCalls);

        using var recentQuery = queryHost.Client.GetAsync("/api/hineba/catalogo/busquedas-recientes?userId=" + Guid.NewGuid()).GetAwaiter().GetResult();
        Equal(HttpStatusCode.BadRequest, recentQuery.StatusCode);
    }

    private static void Spec007ErrorContract()
    {
        using var notFoundHost = new HinebaCatalogHttpHarness();
        notFoundHost.Repository.OperationFailure = new HinebaCatalogOperationException("NOT_FOUND", "El producto no está disponible.", 404);
        using var missing = notFoundHost.Client.PutAsJsonAsync("/api/hineba/catalogo/productos/marca",
            new { productId = 404, brandId = 4, brandIdEsperado = 3 }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.NotFound, missing.StatusCode);
        var missingBody = missing.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        False(missingBody.Contains("sql", StringComparison.OrdinalIgnoreCase), "404 must not expose SQL details");

        using var conflictHost = new HinebaCatalogHttpHarness();
        conflictHost.Repository.OperationFailure = new HinebaCatalogOperationException("CONFLICT", "El registro cambió.", 409);
        using var conflict = conflictHost.Client.PutAsJsonAsync("/api/hineba/catalogo/productos/costo",
            new { productId = 42, cost = 12m, preciosEsperados = new[] { new { priceId = 9, cost = 10m, price = 20m } } }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        False(conflict.Content.ReadAsStringAsync().GetAwaiter().GetResult().Contains("sql", StringComparison.OrdinalIgnoreCase),
            "409 must not expose SQL details");

        using var unavailableHost = new HinebaCatalogHttpHarness();
        unavailableHost.Repository.ThrowUnavailable = true;
        using var unavailable = unavailableHost.Client.PostAsJsonAsync("/api/hineba/catalogo/referencias/detalle",
            new { codigo = "AB-1", descripcion = "Bomba", alcance = "referencia" }).GetAwaiter().GetResult();
        Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        False(unavailable.Content.ReadAsStringAsync().GetAwaiter().GetResult().Contains("database", StringComparison.OrdinalIgnoreCase),
            "503 must not expose database details");
    }

    private static void Spec008DeactivateRouteContract()
    {
        using var host = new HinebaCatalogHttpHarness();
        using var response = host.DeleteProduct(new { productId = 42 });
        Equal(HttpStatusCode.NoContent, response.StatusCode);
        Equal(1, host.Repository.DeactivateProductCalls);
        Equal(UserA, host.Repository.LastUserId);
        Equal(HinebaApplication, host.Repository.LastApplicationId);
        Equal(42, host.Repository.LastProductId);

        using var swagger = JsonDocument.Parse(host.Client.GetStringAsync("/swagger/RAG-INVENTORY/swagger.json").GetAwaiter().GetResult());
        var operation = swagger.RootElement.GetProperty("paths")
            .GetProperty("/api/hineba/catalogo/productos")
            .GetProperty("delete");
        Equal("desactivarProductoCatalogo", operation.GetProperty("operationId").GetString());
        True(operation.GetProperty("responses").TryGetProperty("204", out _), "DELETE must declare HTTP 204 success");
        Equal("Bearer", operation.GetProperty("security")[0].EnumerateObject().Single().Name);
        True(operation.TryGetProperty("requestBody", out var requestBody), "DELETE must receive ProductId in its body");
        var schemaReference = requestBody.GetProperty("content").GetProperty("application/json")
            .GetProperty("schema").GetProperty("$ref").GetString()!;
        var schemaName = schemaReference[(schemaReference.LastIndexOf('/') + 1)..];
        var schema = swagger.RootElement.GetProperty("components").GetProperty("schemas").GetProperty(schemaName);
        Equal(1, schema.GetProperty("properties").EnumerateObject().Count());
        True(schema.GetProperty("properties").TryGetProperty("productId", out _), "Body must contain productId");
        Equal(false, schema.GetProperty("additionalProperties").GetBoolean());
        True(!operation.TryGetProperty("parameters", out var parameters) || parameters.GetArrayLength() == 0,
            "DELETE must not declare URL parameters");
    }

    private static void Spec008DeactivateAuthorizationContract()
    {
        using (var invalidId = new HinebaCatalogHttpHarness())
        {
            using var response = invalidId.DeleteProduct(new { productId = 0 });
            Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Equal(0, invalidId.Repository.DeactivateProductCalls);
        }

        using (var malformedId = new HinebaCatalogHttpHarness())
        {
            using var response = malformedId.DeleteProduct(new { productId = "no-es-entero" });
            Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Equal(0, malformedId.Repository.DeactivateProductCalls);
        }

        using (var missingBody = new HinebaCatalogHttpHarness())
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/hineba/catalogo/productos")
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            };
            using var response = missingBody.Client.SendAsync(request).GetAwaiter().GetResult();
            Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Equal(0, missingBody.Repository.DeactivateProductCalls);
        }

        using (var callerCompany = new HinebaCatalogHttpHarness())
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete,
                "/api/hineba/catalogo/productos?generalCompanyId=" + Guid.NewGuid())
            {
                Content = JsonContent.Create(new { productId = 42 })
            };
            using var response = callerCompany.Client.SendAsync(request).GetAwaiter().GetResult();
            Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Equal(0, callerCompany.Repository.DeactivateProductCalls);
        }

        using (var callerBody = new HinebaCatalogHttpHarness())
        {
            using var response = callerBody.DeleteProduct(new
            {
                productId = 42,
                userId = Guid.NewGuid(),
                generalCompanyId = Guid.NewGuid()
            });
            Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Equal(0, callerBody.Repository.DeactivateProductCalls);
        }

        using (var noToken = new HinebaCatalogHttpHarness())
        {
            noToken.Client.DefaultRequestHeaders.Authorization = null;
            using var response = noToken.DeleteProduct(new { productId = 42 });
            Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Equal(0, noToken.Repository.DeactivateProductCalls);
        }

        using (var reader = new HinebaCatalogHttpHarness())
        {
            reader.Repository.AdminAllowed = false;
            using var response = reader.DeleteProduct(new { productId = 42 });
            Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Equal(1, reader.Repository.DeactivateProductCalls);
        }

        using var wrongApplication = new HinebaCatalogHttpHarness(applicationId: Guid.NewGuid());
        using var wrongAppResponse = wrongApplication.DeleteProduct(new { productId = 42 });
        Equal(HttpStatusCode.Forbidden, wrongAppResponse.StatusCode);
        Equal(1, wrongApplication.Repository.DeactivateProductCalls);
    }

    private static void Spec008DeactivateErrorContract()
    {
        using (var notFoundHost = new HinebaCatalogHttpHarness())
        {
            notFoundHost.Repository.OperationFailure = new HinebaCatalogOperationException(
                "NOT_FOUND", "El producto no está disponible.", 404);
            using var response = notFoundHost.DeleteProduct(new { productId = 404 });
            Equal(HttpStatusCode.NotFound, response.StatusCode);
            False(response.Content.ReadAsStringAsync().GetAwaiter().GetResult().Contains("sql", StringComparison.OrdinalIgnoreCase),
                "404 must not expose SQL details");
        }

        using (var conflictHost = new HinebaCatalogHttpHarness())
        {
            conflictHost.Repository.OperationFailure = new HinebaCatalogOperationException(
                "CONFLICT", "El registro cambió.", 409);
            using var response = conflictHost.DeleteProduct(new { productId = 42 });
            Equal(HttpStatusCode.Conflict, response.StatusCode);
            False(response.Content.ReadAsStringAsync().GetAwaiter().GetResult().Contains("sql", StringComparison.OrdinalIgnoreCase),
                "409 must not expose SQL details");
        }

        using var unavailableHost = new HinebaCatalogHttpHarness();
        unavailableHost.Repository.ThrowUnavailable = true;
        using var unavailable = unavailableHost.DeleteProduct(new { productId = 42 });
        Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        False(unavailable.Content.ReadAsStringAsync().GetAwaiter().GetResult().Contains("database", StringComparison.OrdinalIgnoreCase),
            "503 must not expose database details");
    }

    private static SearchRequestJson ValidRequest() => new()
    {
        modoConsulta = "texto",
        texto = "válvula ", familyId = 4, brandId = null,
        soloVariasOpciones = true, soloConCosto = true, activo = true,
        pagina = 4, tamanoPagina = 25, registrarBusqueda = true
    };

    private static string HinebaRoot() => Path.GetFullPath(Path.Combine(ProjectRoot(), "..", "Hineba"));

    private static string ProjectRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && directory.Name != "Mantarraya.Auth.Api.Tests")
            directory = directory.Parent;
        if (directory?.Parent is { } apiRoot)
            return apiRoot.FullName;

        var workingDirectory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (workingDirectory is not null
            && !Directory.Exists(Path.Combine(workingDirectory.FullName, "API", "Mantarraya.Auth.Api.Tests")))
            workingDirectory = workingDirectory.Parent;
        return workingDirectory is null
            ? throw new InvalidOperationException("API project root was not found.")
            : Path.Combine(workingDirectory.FullName, "API");
    }

    private static void Equal<T>(T expected, T? actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual!))
            throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
    }

    private static void True(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static void False(bool value, string message)
    {
        if (value) throw new InvalidOperationException(message);
    }

    private static void Contains(string expected, string actual)
    {
        if (!actual.Contains(expected, StringComparison.Ordinal))
            throw new InvalidOperationException($"Expected content to include '{expected}'.");
    }

    private sealed record SearchRequestJson
    {
        public string? modoConsulta { get; init; }
        public string? texto { get; init; }
        public int? familyId { get; init; }
        public int? brandId { get; init; }
        public bool soloVariasOpciones { get; init; }
        public bool soloConCosto { get; init; }
        public bool activo { get; init; }
        public int pagina { get; init; }
        public int tamanoPagina { get; init; }
        public bool registrarBusqueda { get; init; }

        public CatalogSearchRequest ToModel() => new()
        {
            ModoConsulta = modoConsulta,
            Texto = texto,
            FamilyId = familyId,
            BrandId = brandId,
            SoloVariasOpciones = soloVariasOpciones,
            SoloConCosto = soloConCosto,
            Activo = activo,
            Pagina = pagina,
            TamanoPagina = tamanoPagina,
            RegistrarBusqueda = registrarBusqueda
        };
    }
}

internal sealed class HinebaCatalogHttpHarness : IDisposable
{
    private const string TestIssuer = "spec006-local";
    private const string TestAudience = "spec006-tests";
    private static readonly byte[] SigningKey = Encoding.UTF8.GetBytes("spec006-catalog-test-signing-key-only-0123456789-abcd");
    private readonly WebApplication _app;
    public HttpClient Client { get; }
    public FakeHinebaCatalogRepository Repository { get; } = new();
    public FakeHinebaInventoryMobileService MobileService { get; } = new();

    public HinebaCatalogHttpHarness(Guid? userId = null, Guid? applicationId = null, string role = "HINADMIN")
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().ConfigureApiBehaviorOptions(options =>
            options.InvalidModelStateResponseFactory = _ => new BadRequestObjectResult(
                new CatalogApiError("INVALID_REQUEST", "Los datos de la solicitud no son válidos.")))
            .AddApplicationPart(typeof(HinebaCatalogController).Assembly)
            .AddControllersAsServices();
        builder.Services.AddSingleton<IHinebaCatalogRepository>(Repository);
        builder.Services.AddSingleton<IHinebaInventoryMobileService>(MobileService);
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options => options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = TestIssuer,
                ValidAudience = TestAudience,
                IssuerSigningKey = new SymmetricSecurityKey(SigningKey),
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true
            });
        builder.Services.AddAuthorization();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options =>
        {
            foreach (var document in new[] { "Auth", "Logs", "RAG-Refacciones", "RAG-TURNNO", "Notifications", "RAG-INVENTORY" })
                options.SwaggerDoc(document, new OpenApiInfo { Title = document, Version = "v1" });
            options.DocInclusionPredicate((name, description) =>
                !string.IsNullOrWhiteSpace(description.GroupName)
                && string.Equals(description.GroupName, name, StringComparison.OrdinalIgnoreCase));
            options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Name = "Authorization", Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT"
            });
            options.OperationFilter<HinebaCatalogBearerSecurityOperationFilter>();
            options.OperationFilter<HinebaInventoryAdjustmentOperationFilter>();
            options.SchemaFilter<HinebaCatalogRequestSchemaFilter>();
        });

        _app = builder.Build();
        _app.UseSwagger();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapControllers();
        _app.StartAsync().GetAwaiter().GetResult();
        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        Client = new HttpClient { BaseAddress = new Uri(address) };
        Client.DefaultRequestHeaders.Authorization = new("Bearer", Token(userId ?? HinebaCatalogContractTests.UserA, applicationId ?? HinebaCatalogContractTests.HinebaApplication, role));
    }

    public HttpResponseMessage PostSearch<T>(T request) =>
        Client.PostAsJsonAsync("/api/hineba/catalogo/consultar", request).GetAwaiter().GetResult();

    public HttpResponseMessage DeleteProduct<T>(T request)
    {
        using var message = new HttpRequestMessage(HttpMethod.Delete, "/api/hineba/catalogo/productos")
        {
            Content = JsonContent.Create(request)
        };
        return Client.SendAsync(message).GetAwaiter().GetResult();
    }

    private static string Token(Guid? userId, Guid? applicationId, string role)
    {
        var claims = new List<Claim>();
        if (userId.HasValue) claims.Add(new Claim(JwtRegisteredClaimNames.Sub, userId.Value.ToString()));
        if (applicationId.HasValue) claims.Add(new Claim("applicationId", applicationId.Value.ToString()));
        claims.Add(new Claim(ClaimTypes.Role, role));
        var token = new JwtSecurityToken(
            TestIssuer,
            TestAudience,
            claims,
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(SigningKey), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public void Dispose()
    {
        Client.Dispose();
        _app.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}

internal sealed class FakeHinebaInventoryMobileService : IHinebaInventoryMobileService
{
    public CatalogInventoryMobileRequest? LastRequest { get; private set; }
    public Guid LastUserId { get; private set; }
    public Guid LastApplicationId { get; private set; }

    public Task<HinebaInventoryMobileResult> ExecuteAsync(Guid userId, Guid applicationId,
        CatalogInventoryMobileRequest request, CancellationToken cancellationToken)
    {
        LastRequest = request;
        LastUserId = userId;
        LastApplicationId = applicationId;
        var result = request.Action == "photo"
            ? new HinebaInventoryMobileResult(new CatalogInventoryMobileResponse(
                "NO_PHOTO", request.ProductId, null, null, 0m, null, null, false, null, null), NoPhoto: true)
            : new HinebaInventoryMobileResult(new CatalogInventoryMobileResponse(
                "RESERVED", request.ProductId, request.OperationId, null, 0m, Guid.NewGuid(), 1, request.Photo is not null, null, "RESERVED"));
        return Task.FromResult(result);
    }
}

internal sealed class FakeHinebaCatalogRepository : IHinebaCatalogRepository
{
    public Func<CatalogInventoryMobileSqlRequest, CatalogInventoryMobileSqlRow?>? InventoryAction { get; set; }
    public bool Allowed { get; set; } = true;
    public bool AdminAllowed { get; set; } = true;
    public bool ThrowUnavailable { get; set; }
    public int? ReferenceProductFamilyId { get; set; } = 8;
    public decimal? ReferenceGeneralQuantity { get; set; }
    public int SearchCalls { get; private set; }
    public int ExportCalls { get; private set; }
    public int DetailCalls { get; private set; }
    public int StockBalanceUpdateCalls { get; private set; }
    public int CostUpdateCalls { get; private set; }
    public int BrandUpdateCalls { get; private set; }
    public int DeactivateProductCalls { get; private set; }
    public int BrandListCalls { get; private set; }
    public int CreateProductCalls { get; private set; }
    public int CreateProductDetailCalls { get; private set; }
    public int AdminListCalls { get; private set; }
    public int AdminSaveCalls { get; private set; }
    public int AdminDeactivateCalls { get; private set; }
    public HinebaCatalogOperationException? OperationFailure { get; set; }
    public Guid LastUserId { get; private set; }
    public Guid LastApplicationId { get; private set; }
    public CatalogSearchRequest? LastRequest { get; private set; }
    public CatalogExportRequest? LastExportRequest { get; private set; }
    public CatalogReferenceDetailRequest? LastDetailRequest { get; private set; }
    public CatalogStockBalanceUpdateRequest? LastStockBalanceRequest { get; private set; }
    public string? LastBrandSearch { get; private set; }
    public int LastProductId { get; private set; }
    public CatalogCostUpdateRequest? LastCostRequest { get; private set; }
    public CatalogCreateProductRequest? LastCreateProductRequest { get; private set; }
    public CatalogCreateProductDetailRequest? LastCreateDetailRequest { get; private set; }
    public int? LastFamilyId { get; private set; }
    public string? LastAdminEntity { get; private set; }
    public CatalogAdminListRequest? LastAdminListRequest { get; private set; }
    public CatalogAdminSaveRequest? LastAdminSaveRequest { get; private set; }
    public CatalogAdminDeactivateRequest? LastAdminDeactivateRequest { get; private set; }

    public Task<CatalogSearchResponse?> SearchAsync(Guid userId, Guid applicationId, CatalogSearchRequest request, CancellationToken cancellationToken)
    {
        SearchCalls++;
        LastUserId = userId;
        LastApplicationId = applicationId;
        LastRequest = request;
        if (OperationFailure is not null) throw OperationFailure;
        if (ThrowUnavailable) throw new HinebaCatalogUnavailableException();
        var filtersApplied = request.ModoConsulta == "filtros";
        return Task.FromResult<CatalogSearchResponse?>(Allowed ? new CatalogSearchResponse(
            new CatalogSummary(75, 6, 12),
            new CatalogAvailableFilters([], []),
            new CatalogAppliedCriteria(request.ModoConsulta!, request.ModoConsulta == "texto" ? request.Texto! : string.Empty,
                filtersApplied ? request.FamilyId : null, filtersApplied ? request.BrandId : null,
                filtersApplied && request.SoloVariasOpciones!.Value, filtersApplied && request.SoloConCosto!.Value,
                !filtersApplied || request.Activo!.Value, request.Pagina!.Value, request.TamanoPagina!.Value),
            [], new CatalogPagination(request.Pagina!.Value, request.TamanoPagina!.Value, 25, 1)) : null);
    }

    public Task<CatalogExportResponse?> ExportAsync(Guid userId, Guid applicationId, CatalogExportRequest request, CancellationToken cancellationToken)
    {
        ExportCalls++;
        LastUserId = userId;
        LastApplicationId = applicationId;
        LastExportRequest = request;
        if (ThrowUnavailable) throw new HinebaCatalogUnavailableException();
        return Task.FromResult<CatalogExportResponse?>(Allowed && applicationId == HinebaCatalogContractTests.HinebaApplication
            ? new CatalogExportResponse(1,
                [new CatalogExportRow("0121-1/4-18", null, 0m, 9.59m, null,
                    "CONEXIÓN RECTA HEXAGONAL DE 1/4 MM A 1/8", "SINAPULSE")])
            : null);
    }

    public Task<IReadOnlyList<CatalogRecentSearch>?> GetRecentSearchesAsync(Guid userId, Guid applicationId, CancellationToken cancellationToken)
    {
        SearchCalls++;
        LastUserId = userId;
        LastApplicationId = applicationId;
        if (OperationFailure is not null) throw OperationFailure;
        if (ThrowUnavailable) throw new HinebaCatalogUnavailableException();
        IReadOnlyList<CatalogRecentSearch>? rows = Allowed
            ? Enumerable.Range(0, 10).Select(index => new CatalogRecentSearch(
                index == 0
                    ? userId == HinebaCatalogContractTests.UserA ? "Zulema" : $"usuario-{userId:D}"
                    : $"Término {index}",
                new DateTimeOffset(2026, 11, 3, 10, 0, 0, TimeSpan.Zero).AddMinutes(-index))).ToArray()
            : null;
        return Task.FromResult(rows);
    }

    public Task<CatalogReferenceDetailResponse?> GetReferenceDetailAsync(Guid userId, Guid applicationId,
        CatalogReferenceDetailRequest request, CancellationToken cancellationToken)
    {
        DetailCalls++; LastUserId = userId; LastApplicationId = applicationId; LastDetailRequest = request;
        if (OperationFailure is not null) throw OperationFailure;
        if (ThrowUnavailable) throw new HinebaCatalogUnavailableException();
        IReadOnlyList<CatalogReferenceOption> options = AdminAllowed
            ? [new CatalogReferenceOption(42, 4, "Marca", request.Descripcion!, 2, 10m, 11.6m, 7m, true, true, [])]
            : [new CatalogReferenceOption(42, 4, "Marca", request.Descripcion!, 2, 10m, 11.6m, 7m, true, false, [])];
        return Task.FromResult<CatalogReferenceDetailResponse?>(Allowed
            ? new CatalogReferenceDetailResponse(request.Codigo!, request.Descripcion!, 1, 1,
                ReferenceProductFamilyId, ReferenceGeneralQuantity, options)
            : null);
    }

    public Task<CatalogReferenceDescriptionUpdateResponse?> UpdateReferenceDescriptionAsync(Guid userId,
        Guid applicationId, CatalogReferenceDescriptionUpdateRequest request, CancellationToken cancellationToken)
    {
        LastUserId = userId; LastApplicationId = applicationId;
        if (OperationFailure is not null) throw OperationFailure;
        if (ThrowUnavailable) throw new HinebaCatalogUnavailableException();
        return Task.FromResult<CatalogReferenceDescriptionUpdateResponse?>(Allowed && AdminAllowed
            ? new CatalogReferenceDescriptionUpdateResponse(request.Codigo!.Trim(), request.FamilyId!.Value,
                request.Descripcion!.Trim(), 1)
            : null);
    }

    public Task<CatalogStockBalanceUpdateResponse?> SetStockBalanceAsync(Guid userId, Guid applicationId,
        CatalogStockBalanceUpdateRequest request, CancellationToken cancellationToken)
    {
        StockBalanceUpdateCalls++;
        LastUserId = userId; LastApplicationId = applicationId; LastStockBalanceRequest = request;
        if (OperationFailure is not null) throw OperationFailure;
        if (ThrowUnavailable) throw new HinebaCatalogUnavailableException();
        if (!Allowed || !AdminAllowed || applicationId != HinebaCatalogContractTests.HinebaApplication)
            return Task.FromResult<CatalogStockBalanceUpdateResponse?>(null);
        var row = new CatalogStockBalanceUpdateRow("APPLIED", request.ProductId!.Value, 456, request.TargetOnHandQuantity!.Value);
        return Task.FromResult<CatalogStockBalanceUpdateResponse?>(CatalogStockBalanceResponseMapper.Map(row, request));
    }

    public Task<CatalogInventoryMobileSqlRow?> ExecuteInventoryMobileActionAsync(Guid userId, Guid applicationId,
        CatalogInventoryMobileSqlRequest request, CancellationToken cancellationToken)
    {
        LastUserId = userId; LastApplicationId = applicationId;
        if (OperationFailure is not null) throw OperationFailure;
        if (ThrowUnavailable) throw new HinebaCatalogUnavailableException();
        if (Allowed && InventoryAction is not null) return Task.FromResult(InventoryAction(request));
        return Task.FromResult<CatalogInventoryMobileSqlRow?>(Allowed
            ? new CatalogInventoryMobileSqlRow { Outcome = "NO_PHOTO", ProductId = request.ProductId ?? 42 }
            : null);
    }

    public Task<IReadOnlyList<CatalogBrand>?> GetBrandsAsync(Guid userId, Guid applicationId, string? search,
        CancellationToken cancellationToken)
    {
        LastUserId = userId; LastApplicationId = applicationId; LastBrandSearch = search;
        BrandListCalls++;
        if (OperationFailure is not null) throw OperationFailure;
        if (ThrowUnavailable) throw new HinebaCatalogUnavailableException();
        return Task.FromResult<IReadOnlyList<CatalogBrand>?>(Allowed ? [new CatalogBrand(4, "Marca", "Descripción")] : null);
    }

    public Task<CatalogCostUpdateResponse?> UpdateCostAsync(Guid userId, Guid applicationId, int productId,
        CatalogCostUpdateRequest request, CancellationToken cancellationToken)
    {
        CostUpdateCalls++; LastUserId = userId; LastApplicationId = applicationId;
        LastProductId = productId; LastCostRequest = request;
        if (OperationFailure is not null) throw OperationFailure;
        if (ThrowUnavailable) throw new HinebaCatalogUnavailableException();
        IReadOnlyList<CatalogCostUpdateRow> rows = [new CatalogCostUpdateRow(9, 3, request.Cost!.Value, 11.6m, 20m)];
        return Task.FromResult<CatalogCostUpdateResponse?>(Allowed && AdminAllowed
            ? new CatalogCostUpdateResponse(productId, rows) : null);
    }

    public Task<CatalogBrandUpdateResponse?> UpdateBrandAsync(Guid userId, Guid applicationId, int productId,
        CatalogBrandUpdateRequest request, CancellationToken cancellationToken)
    {
        BrandUpdateCalls++; LastUserId = userId; LastApplicationId = applicationId; LastProductId = productId;
        if (OperationFailure is not null) throw OperationFailure;
        if (ThrowUnavailable) throw new HinebaCatalogUnavailableException();
        return Task.FromResult<CatalogBrandUpdateResponse?>(Allowed && AdminAllowed
            ? new CatalogBrandUpdateResponse(productId, request.BrandId!.Value, "Marca") : null);
    }

    public Task<bool?> DeactivateProductAsync(Guid userId, Guid applicationId, int productId,
        CancellationToken cancellationToken)
    {
        DeactivateProductCalls++; LastUserId = userId; LastApplicationId = applicationId; LastProductId = productId;
        if (OperationFailure is not null) throw OperationFailure;
        if (ThrowUnavailable) throw new HinebaCatalogUnavailableException();
        return Task.FromResult<bool?>(Allowed && AdminAllowed
            && applicationId == HinebaCatalogContractTests.HinebaApplication ? true : null);
    }

    public Task<CatalogFamilyPriceListsResponse?> GetFamiliesAndPriceListsAsync(Guid userId, Guid applicationId,
        int? familyId, CancellationToken cancellationToken)
    {
        LastUserId = userId; LastApplicationId = applicationId; LastFamilyId = familyId;
        if (OperationFailure is not null) throw OperationFailure;
        if (ThrowUnavailable) throw new HinebaCatalogUnavailableException();
        return Task.FromResult<CatalogFamilyPriceListsResponse?>(Allowed
            ? new CatalogFamilyPriceListsResponse([new CatalogFamily(12, "Familia", "Descripción")],
                familyId.HasValue ? [new CatalogPriceList(3, "Lista", 1.3m, true)] : []) : null);
    }

    public Task<CatalogCreateProductResponse?> CreateProductAsync(Guid userId, Guid applicationId,
        CatalogCreateProductRequest request, CancellationToken cancellationToken)
    {
        CreateProductCalls++; LastUserId = userId; LastApplicationId = applicationId; LastCreateProductRequest = request;
        if (OperationFailure is not null) throw OperationFailure;
        if (ThrowUnavailable) throw new HinebaCatalogUnavailableException();
        return Task.FromResult<CatalogCreateProductResponse?>(Allowed && AdminAllowed
            ? new CatalogCreateProductResponse(123, 456, request.FamilyId!.Value, request.BrandId!.Value,
                request.CodigoBusqueda!, request.DescripcionPrincipal!,
                [new CatalogCreatePrice(901, 1, 1.3m, true, request.Cost!.Value, request.Cost.Value * 1.16m, 189.25m),
                 new CatalogCreatePrice(902, 3, 1.5m, false, request.Cost.Value, request.Cost.Value, 220m)]) : null);
    }

    public Task<CatalogCreateProductResponse?> CreateProductDetailAsync(Guid userId, Guid applicationId,
        CatalogCreateProductDetailRequest request, CancellationToken cancellationToken)
    {
        CreateProductDetailCalls++; LastUserId = userId; LastApplicationId = applicationId; LastCreateDetailRequest = request;
        if (OperationFailure is not null) throw OperationFailure;
        if (ThrowUnavailable) throw new HinebaCatalogUnavailableException();
        return Task.FromResult<CatalogCreateProductResponse?>(Allowed && AdminAllowed
            ? new CatalogCreateProductResponse(123, 457, 12, request.BrandId!.Value,
                request.CodigoBusqueda!, request.DescripcionPrincipal!,
                [new CatalogCreatePrice(903, 3, 1.3m, true, request.Cost!.Value, request.Cost.Value * 1.16m, 190m)]) : null);
    }

    public Task<CatalogAdminPage?> GetAdminBrandsAsync(Guid userId, Guid applicationId,
        CatalogAdminListRequest request, CancellationToken cancellationToken) =>
        GetAdminPage(userId, applicationId, "Marca", request);

    public Task<CatalogAdminPage?> GetAdminFamiliesAsync(Guid userId, Guid applicationId,
        CatalogAdminListRequest request, CancellationToken cancellationToken) =>
        GetAdminPage(userId, applicationId, "Familia", request);

    private Task<CatalogAdminPage?> GetAdminPage(Guid userId, Guid applicationId, string entity,
        CatalogAdminListRequest request)
    {
        AdminListCalls++; LastUserId = userId; LastApplicationId = applicationId;
        LastAdminEntity = entity; LastAdminListRequest = request;
        if (OperationFailure is not null) throw OperationFailure;
        if (ThrowUnavailable) throw new HinebaCatalogUnavailableException();
        CatalogAdminPage? response = Allowed && applicationId == HinebaCatalogContractTests.HinebaApplication
            ? new CatalogAdminPage([new CatalogAdminEntry(101, entity == "Marca" ? "Marca" : "Familia",
                    "Descripción", 12, "Activa", null)], 1, request.Pagina!.Value, request.TamanoPagina!.Value,
                1, 1, 1, new CatalogAdminSummary(20, 15, 5))
            : null;
        return Task.FromResult(response);
    }

    public Task<CatalogAdminEntry?> SaveAdminMasterAsync(Guid userId, Guid applicationId, string entity,
        CatalogAdminSaveRequest request, CancellationToken cancellationToken)
    {
        AdminSaveCalls++; LastUserId = userId; LastApplicationId = applicationId;
        LastAdminEntity = entity; LastAdminSaveRequest = request;
        if (OperationFailure is not null) throw OperationFailure;
        if (ThrowUnavailable) throw new HinebaCatalogUnavailableException();
        return Task.FromResult<CatalogAdminEntry?>(Allowed && AdminAllowed
            && applicationId == HinebaCatalogContractTests.HinebaApplication
            ? new CatalogAdminEntry(request.Id ?? 202, request.Nombre!, request.Descripcion, 0,
                request.Estado == true ? "Activa" : "Baja lógica", DateTimeOffset.UtcNow)
            : null);
    }

    public Task<CatalogAdminEntry?> DeactivateAdminMasterAsync(Guid userId, Guid applicationId, string entity,
        CatalogAdminDeactivateRequest request, CancellationToken cancellationToken)
    {
        AdminDeactivateCalls++; LastUserId = userId; LastApplicationId = applicationId;
        LastAdminEntity = entity; LastAdminDeactivateRequest = request;
        if (OperationFailure is not null) throw OperationFailure;
        if (ThrowUnavailable) throw new HinebaCatalogUnavailableException();
        return Task.FromResult<CatalogAdminEntry?>(Allowed && AdminAllowed
            && applicationId == HinebaCatalogContractTests.HinebaApplication
            ? new CatalogAdminEntry(request.Id!.Value, "Familia", "Descripción", 12, "Baja lógica", DateTimeOffset.UtcNow)
            : null);
    }
}
