using System.Reflection;
using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Inventory;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Extensions.Logging.Abstractions;

internal static class AlphaInventoryEndpointTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("SPEC018 B2 import/status use fixed body-only POST contracts", RoutesAndJsonContract),
        ("SPEC018 B2 import validates full Alpha lines before persistence", ImportValidation),
        ("SPEC018 B2 import accepts variable quantities and normalized negatives", AlphaFixedWidthAndNegativeNormalization),
        ("SPEC018 B2 validates variable corpus, duplicates and complete sequence before persistence", VariableCorpusValidation),
        ("SPEC018 B2 status reads the import identifier only from body", StatusBodyContract),
        ("SPEC018 B2 authorization is limited to authenticated HINEBA non-guests", ApplicationAuthorization),
        ("SPEC018 B2 localhost HTTP enforces bearer, body-only routes, and safe errors", LocalHttpContract),
        ("SPEC018 B2 repository uses one transaction, 100-row TVP batches, and safe errors", RepositorySafetyContract),
        ("SPEC019 B2 validates the BI body variant without changing the shared routes", BiVariantValidation)
    ];

    private static void RoutesAndJsonContract()
    {
        var route = typeof(RagAlphaInventoryController).GetCustomAttribute<RouteAttribute>();
        Equal("api/rag/inventory/alpha", route?.Template);
        AssertPost(nameof(RagAlphaInventoryController.Import), "import");
        AssertPost(nameof(RagAlphaInventoryController.Status), "status");

        var import = JsonSerializer.Deserialize<AlphaInventoryImportRequest>(
            """{"nombreArchivo":"alpha.txt","hashSha256":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","urlAcceso":"https://hineba.alphaerponline.mx/web/","urlModulo":"https://hineba.alphaerponline.mx/web/inventario","periodoAlpha":"Noviembre 2026","totalLineas":1,"lineas":[{"numeroLinea":1,"almacen":"HINEBA","productoAlphaId":"ABC","existenciaFisica":1.25,"lineaOriginal":""}]}""");
        True(import is not null, "Approved JSON body should deserialize.");
        Equal(1, import!.Lineas.Count);
        Equal("ABC", import.Lineas[0].ProductoAlphaId);
        var status = JsonSerializer.Deserialize<AlphaInventoryStatusRequest>("""{"idImportacion":42}""");
        Equal(42L, status!.IdImportacion);

        var controllerType = typeof(RagAlphaInventoryController);
        True(controllerType.GetCustomAttribute<AuthorizeAttribute>()?.Policy == RagAlphaInventoryAccessPolicy.Name,
            "Both endpoints must use the Alpha inventory authorization policy.");
    }

    private static void ImportValidation()
    {
        var repository = new FakeRepository();
        var controller = CreateController(repository);
        var request = ValidRequest(2);
        var result = controller.Import(request, CancellationToken.None).GetAwaiter().GetResult();
        True(result is OkObjectResult, "A valid full request should reach the repository and return 200.");
        Equal(1, repository.ImportCalls);
        Equal(2, repository.LastImport?.Lineas.Count);

        var badLine = ValidLine(1);
        var invalidLine = new AlphaInventoryLineRequest
        {
            NumeroLinea = badLine.NumeroLinea,
            Almacen = badLine.Almacen,
            ProductoAlphaId = badLine.ProductoAlphaId,
            ExistenciaFisica = 8m,
            LineaOriginal = badLine.LineaOriginal
        };
        var invalid = request.WithLines([invalidLine]);
        var badResult = controller.Import(invalid, CancellationToken.None).GetAwaiter().GetResult();
        True(badResult is BadRequestObjectResult, "A line inconsistent with the original text must be rejected.");
        Equal(1, repository.ImportCalls);

        var badUrl = new AlphaInventoryImportRequest
        {
            NombreArchivo = request.NombreArchivo,
            HashSha256 = request.HashSha256,
            UrlAcceso = "http://hineba.alphaerponline.mx/web/",
            UrlModulo = request.UrlModulo,
            PeriodoAlpha = request.PeriodoAlpha,
            TotalLineas = request.TotalLineas,
            Lineas = request.Lineas
        };
        True(controller.Import(badUrl, CancellationToken.None).GetAwaiter().GetResult() is BadRequestObjectResult,
            "Alpha URL must require HTTPS.");
        Equal(1, repository.ImportCalls);

        controller.HttpContext.Request.QueryString = new QueryString("?id=123");
        True(controller.Import(request, CancellationToken.None).GetAwaiter().GetResult() is BadRequestObjectResult,
            "Any query string must be rejected rather than ignored.");
        Equal(1, repository.ImportCalls);
    }

    private static void AlphaFixedWidthAndNegativeNormalization()
    {
        var repository = new FakeRepository();
        var controller = CreateController(repository);
        var request = ValidRequest(1);

        var tenQuantityLine = "HINEBA".PadRight(10) + "0069-3/8".PadRight(61) + "10.0000";
        Equal(78, tenQuantityLine.Length);
        var tenQuantity = new AlphaInventoryLineRequest
        {
            NumeroLinea = 1,
            Almacen = "HINEBA",
            ProductoAlphaId = "0069-3/8",
            ExistenciaFisica = 10.0000m,
            LineaOriginal = tenQuantityLine
        };
        True(controller.Import(request.WithLines([tenQuantity]), CancellationToken.None).GetAwaiter().GetResult() is OkObjectResult,
            "A complete Alpha line with 10.0000 must reach the repository.");
        Equal(1, repository.ImportCalls);

        var negativeLine = "HINEBA".PadRight(10) + "FARMASTER-04".PadRight(61) + "-8.0500";
        Equal(78, negativeLine.Length);
        var normalizedNegative = new AlphaInventoryLineRequest
        {
            NumeroLinea = 1,
            Almacen = "HINEBA",
            ProductoAlphaId = "FARMASTER-04",
            ExistenciaFisica = 0m,
            LineaOriginal = negativeLine
        };
        True(controller.Import(request.WithLines([normalizedNegative]), CancellationToken.None).GetAwaiter().GetResult() is OkObjectResult,
            "A negative source quantity must be accepted only with zero in the normalized request.");
        Equal(2, repository.ImportCalls);

        var mismatch = new AlphaInventoryLineRequest
        {
            NumeroLinea = normalizedNegative.NumeroLinea,
            Almacen = normalizedNegative.Almacen,
            ProductoAlphaId = normalizedNegative.ProductoAlphaId,
            ExistenciaFisica = 0.01m,
            LineaOriginal = normalizedNegative.LineaOriginal
        };
        True(controller.Import(request.WithLines([mismatch]), CancellationToken.None).GetAwaiter().GetResult() is BadRequestObjectResult,
            "A negative source quantity with a non-zero request quantity must be rejected.");
        Equal(2, repository.ImportCalls);
    }

    private static void VariableCorpusValidation()
    {
        var repository = new FakeRepository();
        var controller = CreateController(repository);
        foreach (var fixture in AlphaInventoryTestData.ValidCases())
        {
            var row = new AlphaInventoryLineRequest { NumeroLinea = 1, Almacen = fixture.Warehouse,
                ProductoAlphaId = fixture.Product, ExistenciaFisica = Math.Max(0m, fixture.Source), LineaOriginal = fixture.Line };
            True(controller.Import(ValidRequest(1).WithLines([row]), CancellationToken.None).GetAwaiter().GetResult() is OkObjectResult,
                "Every known expected fixture must reach persistence.");
        }
        Equal(2692, repository.ImportCalls);
        foreach (var original in AlphaInventoryTestData.InvalidCases())
        {
            var row = new AlphaInventoryLineRequest { NumeroLinea = 1, Almacen = "HINEBA",
                ProductoAlphaId = "ABC123", ExistenciaFisica = 118m, LineaOriginal = original };
            True(controller.Import(ValidRequest(1).WithLines([row]), CancellationToken.None).GetAwaiter().GetResult() is BadRequestObjectResult,
                "Malformed line must fail before repository.");
        }
        var first = ValidLine(1);
        var duplicate = new AlphaInventoryLineRequest { NumeroLinea = 2, Almacen = first.Almacen,
            ProductoAlphaId = first.ProductoAlphaId, ExistenciaFisica = first.ExistenciaFisica, LineaOriginal = first.LineaOriginal };
        True(controller.Import(ValidRequest(2).WithLines([first, duplicate]), CancellationToken.None).GetAwaiter().GetResult() is BadRequestObjectResult,
            "Duplicate key must fail before persistence.");
        True(controller.Import(ValidRequest(2).WithLines([first, ValidLine(3)]), CancellationToken.None).GetAwaiter().GetResult() is BadRequestObjectResult,
            "Sequence gap must fail before persistence.");
        Equal(2692, repository.ImportCalls);
    }

    private static void StatusBodyContract()
    {
        var repository = new FakeRepository { StatusResult = new AlphaInventoryStatusResponse(
            42, "alpha.txt", "AABB", "https://hineba.alphaerponline.mx/web/",
            "https://hineba.alphaerponline.mx/web/inventario", "Noviembre 2026",
            DateTime.UtcNow, null, "Completada", 1, 1, 0, null) };
        var controller = CreateController(repository);
        var response = controller.Status(new AlphaInventoryStatusRequest(42), CancellationToken.None).GetAwaiter().GetResult();
        True(response is OkObjectResult, "Existing import must return 200.");
        Equal(42L, repository.LastStatusId);
        True(controller.Status(new AlphaInventoryStatusRequest(0), CancellationToken.None).GetAwaiter().GetResult()
            is BadRequestObjectResult, "Invalid status id must be rejected.");
        repository.StatusResult = null;
        True(controller.Status(new AlphaInventoryStatusRequest(43), CancellationToken.None).GetAwaiter().GetResult()
            is NotFoundObjectResult, "Unknown import must return 404.");
    }

    private static void ApplicationAuthorization()
    {
        var authorized = Principal("HINEBA", "1F617ABD-04D7-F111-BF5B-000D3AFBE155", "USER");
        True(RagAlphaInventoryAccessPolicy.Allows(authorized), "Authenticated HINEBA account should be admitted.");
        True(!RagAlphaInventoryAccessPolicy.Allows(Principal("TURNNO", "9CEDF724-D6FE-F011-832E-0022487BBE5D", "USER")),
            "A different application must be rejected.");
        True(!RagAlphaInventoryAccessPolicy.Allows(Principal("HINEBA", "1F617ABD-04D7-F111-BF5B-000D3AFBE155", "GUEST")),
            "Guest role must be rejected.");
        True(!RagAlphaInventoryAccessPolicy.Allows(new ClaimsPrincipal()), "Unauthenticated principal must be rejected.");
    }

    private static void RepositorySafetyContract()
    {
        var apiRoot = ApiProjectRoot();
        var source = File.ReadAllText(Path.Combine(apiRoot, "Data", "RagAlphaInventoryRepository.cs"));
        Contains("BeginTransactionAsync", source);
        Contains("offset += 100", source);
        Contains("AsTableValuedParameter(\"[HINEBA].[TVP_ALPHA_INVENTARIO_STAGING]\")", source);
        Contains("transaction.CommitAsync", source);
        Contains("transaction.RollbackAsync", source);
        Contains("CommandType.StoredProcedure", source);
        Contains("SP_INICIAR_IMPORTACION_ALPHA_INVENTARIO", source);
        Contains("SP_RECIBIR_LOTE_ALPHA_INVENTARIO", source);
        Contains("SP_COMPLETAR_IMPORTACION_ALPHA_INVENTARIO", source);
        Contains("SP_CONSULTAR_IMPORTACION_ALPHA_INVENTARIO", source);
        Contains("if (start.EsDuplicada)", source);
        Contains("return ToResponse(start, esDuplicada: true)", source);
        var controller = File.ReadAllText(Path.Combine(apiRoot, "Controllers", "Rag", "RagAlphaInventoryController.cs"));
        Contains("No fue posible completar la importación", controller);
        False(controller.Contains("ex.Message", StringComparison.Ordinal), "SQL exception messages must not be returned.");
        False(controller.Contains("[FromQuery]", StringComparison.Ordinal), "Endpoint contract cannot accept query parameters.");
        False(controller.Contains("[FromRoute]", StringComparison.Ordinal), "Endpoint contract cannot accept route parameters.");
    }

    private static void BiVariantValidation()
    {
        var repository = new FakeRepository();
        var controller = CreateController(repository);
        var request = ValidBiRequest(2);
        True(controller.Import(request, CancellationToken.None).GetAwaiter().GetResult() is OkObjectResult,
            "A valid BI body should use the shared import action.");
        Equal(1, repository.ImportCalls);
        Equal("ALMACEN_BI", repository.LastImport?.TipoCarga);
        Equal(2, repository.LastImport?.ProductosBi.Count);

        var legacy = ValidRequest(1);
        True(controller.Import(legacy, CancellationToken.None).GetAwaiter().GetResult() is OkObjectResult,
            "An omitted tipoCarga must retain the legacy ALMACEN default.");
        Equal("ALMACEN", repository.LastImport?.TipoCarga);

        var mixed = new AlphaInventoryImportRequest
        {
            TipoCarga = "ALMACEN_BI", NombreArchivo = request.NombreArchivo, HashSha256 = new string('B', 64),
            UrlAcceso = request.UrlAcceso, UrlModulo = request.UrlModulo, PeriodoAlpha = request.PeriodoAlpha,
            TotalLineas = 1, Lineas = [ValidLine(1)], ProductosBi = [ValidBiProduct(1)]
        };
        True(controller.Import(mixed, CancellationToken.None).GetAwaiter().GetResult() is BadRequestObjectResult,
            "BI payload must reject non-empty physical lines.");

        var repeated = new AlphaInventoryImportRequest
        {
            TipoCarga = "ALMACEN_BI", NombreArchivo = request.NombreArchivo, HashSha256 = new string('C', 64),
            UrlAcceso = request.UrlAcceso, UrlModulo = request.UrlModulo, PeriodoAlpha = request.PeriodoAlpha,
            TotalLineas = 2, ProductosBi = [ValidBiProduct(1), ValidBiProduct(1)]
        };
        True(controller.Import(repeated, CancellationToken.None).GetAwaiter().GetResult() is BadRequestObjectResult,
            "BI payload must reject duplicate warehouse and code keys before persistence.");

        var overScale = new AlphaInventoryImportRequest
        {
            TipoCarga = "ALMACEN_BI", NombreArchivo = request.NombreArchivo, HashSha256 = new string('D', 64),
            UrlAcceso = request.UrlAcceso, UrlModulo = request.UrlModulo, PeriodoAlpha = request.PeriodoAlpha,
            TotalLineas = 1, ProductosBi = [new AlphaInventoryBiProductRequest
                { NumeroLinea = 1, Almacen = "HINEBA", Codigo = "A", Descripcion = "A", Clase = "ACCE", Cantidad = 1.000000001m, CostoRegularUnitario = 1m }]
        };
        True(controller.Import(overScale, CancellationToken.None).GetAwaiter().GetResult() is BadRequestObjectResult,
            "BI payload must reject precision beyond decimal(18,8) without rounding.");
        Equal(2, repository.ImportCalls);
    }

    private static void LocalHttpContract()
    {
        using var host = new AlphaInventoryHttpHarness();
        using var unauthenticated = new HttpClient { BaseAddress = host.BaseAddress };
        var unauthResponse = unauthenticated.PostAsJsonAsync("/api/rag/inventory/alpha/status",
            new AlphaInventoryStatusRequest(1)).GetAwaiter().GetResult();
        Equal(HttpStatusCode.Unauthorized, unauthResponse.StatusCode);

        using var valid = host.Client.PostAsJsonAsync("/api/rag/inventory/alpha/import", ValidRequest(1)).GetAwaiter().GetResult();
        Equal(HttpStatusCode.OK, valid.StatusCode);
        Equal(1, host.Repository.ImportCalls);

        using var query = host.Client.PostAsJsonAsync("/api/rag/inventory/alpha/status?idImportacion=1",
            new AlphaInventoryStatusRequest(1)).GetAwaiter().GetResult();
        Equal(HttpStatusCode.BadRequest, query.StatusCode);
        Equal(0L, host.Repository.LastStatusId);

        host.Repository.ThrowOnImport = true;
        using var failed = host.Client.PostAsJsonAsync("/api/rag/inventory/alpha/import", ValidRequest(1)).GetAwaiter().GetResult();
        Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        var responseBody = failed.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        False(responseBody.Contains("SENSITIVE_DB_DETAIL", StringComparison.Ordinal), "Database exception details must not be returned.");
    }

    private static AlphaInventoryImportRequest ValidRequest(int lines) => new()
    {
        NombreArchivo = "alpha.txt",
        HashSha256 = new string('A', 64),
        UrlAcceso = "https://hineba.alphaerponline.mx/web/",
        UrlModulo = "https://hineba.alphaerponline.mx/web/inventario",
        PeriodoAlpha = "Noviembre 2026",
        TotalLineas = lines,
        Lineas = Enumerable.Range(1, lines).Select(ValidLine).ToList()
    };

    private static AlphaInventoryImportRequest ValidBiRequest(int count) => new()
    {
        TipoCarga = "ALMACEN_BI", NombreArchivo = "AlmacenBI.html", HashSha256 = new string('A', 64),
        UrlAcceso = "https://hineba.alphaerponline.mx/web/",
        UrlModulo = "https://hineba.alphaerponline.mx/web/ConsultaInteligente.aspx",
        PeriodoAlpha = "Noviembre 2026", TotalLineas = count,
        ProductosBi = Enumerable.Range(1, count).Select(ValidBiProduct).ToList()
    };

    private static AlphaInventoryBiProductRequest ValidBiProduct(int number) => new()
    {
        NumeroLinea = number, Almacen = "HINEBA", Codigo = $"BI-{number:D4}",
        Descripcion = $"Producto BI {number}", Clase = "ACCE", Cantidad = number + 0.12500001m,
        CostoRegularUnitario = 5.2m
    };

    private static AlphaInventoryLineRequest ValidLine(int number)
    {
        var original = AlphaInventoryTestData.Row("HINEBA", $"ABC{number}", "1.2500");
        return new AlphaInventoryLineRequest
        {
            NumeroLinea = number,
            Almacen = "HINEBA",
            ProductoAlphaId = $"ABC{number}",
            ExistenciaFisica = 1.25m,
            LineaOriginal = original
        };
    }

    private static ClaimsPrincipal Principal(string applicationCode, string applicationId, string role)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim("applicationCode", applicationCode),
            new Claim("applicationId", applicationId),
            new Claim(ClaimTypes.Role, role)
        ], "test");
        return new ClaimsPrincipal(identity);
    }

    private static RagAlphaInventoryController CreateController(FakeRepository repository)
    {
        var controller = new RagAlphaInventoryController(repository, NullLogger<RagAlphaInventoryController>.Instance);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        return controller;
    }

    private static void AssertPost(string actionName, string template)
    {
        var action = typeof(RagAlphaInventoryController).GetMethod(actionName)!;
        var httpPost = action.GetCustomAttribute<HttpPostAttribute>();
        Equal(template, httpPost?.Template);
        True(action.GetParameters().Any(parameter => parameter.GetCustomAttribute<FromBodyAttribute>() is not null),
            "Each endpoint request must bind from JSON body.");
        False(action.GetParameters().Any(parameter => parameter.GetCustomAttribute<FromQueryAttribute>() is not null
            || parameter.GetCustomAttribute<FromRouteAttribute>() is not null), "No query or route parameters are allowed.");
    }

    private static string ApiProjectRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
        foreach (var candidate in new[]
        {
            Path.Combine(directory.FullName, "Mantarraya.Auth.Api"),
            Path.Combine(directory.FullName, "API_dev", "Mantarraya.Auth.Api"),
            Path.Combine(directory.FullName, "API", "Mantarraya.Auth.Api")
        })
            if (File.Exists(Path.Combine(candidate, "Mantarraya.Auth.Api.csproj")) &&
                File.Exists(Path.Combine(candidate, "Data", "RagAlphaInventoryRepository.cs")) &&
                File.Exists(Path.Combine(candidate, "Controllers", "Rag", "RagAlphaInventoryController.cs")))
                return candidate;
        throw new DirectoryNotFoundException("The official API project sources could not be located.");
    }

    private static void Contains(string expected, string value) =>
        True(value.Contains(expected, StringComparison.Ordinal), $"Expected source to contain '{expected}'.");
    private static void False(bool condition, string message) => True(!condition, message);
    private static void True(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
    private static void Equal<T>(T expected, T? actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
    }

    internal sealed class FakeRepository : IRagAlphaInventoryRepository
    {
        public int ImportCalls { get; private set; }
        public AlphaInventoryImportRequest? LastImport { get; private set; }
        public long LastStatusId { get; private set; }
        public AlphaInventoryStatusResponse? StatusResult { get; set; }
        public bool ThrowOnImport { get; set; }

        public Task<AlphaInventoryImportResponse> ImportAsync(AlphaInventoryImportRequest request, CancellationToken cancellationToken)
        {
            ImportCalls++;
            LastImport = request;
            if (ThrowOnImport) throw new InvalidOperationException("SENSITIVE_DB_DETAIL");
            return Task.FromResult(new AlphaInventoryImportResponse(1, "Completada", request.TotalLineas,
                request.TotalLineas, 0, false, DateTime.UtcNow, DateTime.UtcNow, null));
        }

        public Task<AlphaInventoryStatusResponse?> GetStatusAsync(long idImportacion, CancellationToken cancellationToken)
        {
            LastStatusId = idImportacion;
            return Task.FromResult(StatusResult);
        }
    }
}

internal sealed class AlphaInventoryHttpHarness : IDisposable
{
    private const string Issuer = "spec018-local";
    private const string Audience = "spec018-alpha-tests";
    private static readonly byte[] Key = Encoding.UTF8.GetBytes("spec018-alpha-test-signing-key-only-0123456789-abcd");
    private readonly WebApplication _app;
    public HttpClient Client { get; }
    public Uri BaseAddress { get; }
    public AlphaInventoryEndpointTests.FakeRepository Repository { get; } = new();

    public AlphaInventoryHttpHarness(IRagAlphaInventoryRepository? liveRepository = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers()
            .AddApplicationPart(typeof(RagAlphaInventoryController).Assembly)
            .AddControllersAsServices();
        builder.Services.AddSingleton<IRagAlphaInventoryRepository>(liveRepository ?? Repository);
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = Issuer,
                ValidAudience = Audience,
                IssuerSigningKey = new SymmetricSecurityKey(Key),
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true
            });
        builder.Services.AddAuthorization(options => RagAlphaInventoryAccessPolicy.Configure(options));

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapControllers();
        _app.StartAsync().GetAwaiter().GetResult();
        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        BaseAddress = new Uri(address);
        Client = new HttpClient { BaseAddress = BaseAddress };
        Client.DefaultRequestHeaders.Authorization = new("Bearer", CreateToken());
    }

    private static string CreateToken()
    {
        var claims = new[]
        {
            new Claim("applicationCode", "HINEBA"),
            new Claim("applicationId", "1F617ABD-04D7-F111-BF5B-000D3AFBE155"),
            new Claim(ClaimTypes.Role, "ALPHABOT")
        };
        var token = new JwtSecurityToken(Issuer, Audience, claims, expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Key), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public void Dispose()
    {
        Client.Dispose();
        _app.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}

file static class AlphaInventoryTestExtensions
{
    public static AlphaInventoryImportRequest WithLines(this AlphaInventoryImportRequest request, List<AlphaInventoryLineRequest> lines) =>
        new()
        {
            NombreArchivo = request.NombreArchivo,
            HashSha256 = request.HashSha256,
            UrlAcceso = request.UrlAcceso,
            UrlModulo = request.UrlModulo,
            PeriodoAlpha = request.PeriodoAlpha,
            TotalLineas = lines.Count,
            Lineas = lines
        };
}
