using System.Data;
using System.Data.Common;
using Dapper;
using Mantarraya.Auth.Api.Models.HinebaCatalog;
using Mantarraya.Auth.Api.Services;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Mantarraya.Auth.Api.Data;

public interface IHinebaCatalogRepository
{
    Task<CatalogSearchResponse?> SearchAsync(
        Guid userId,
        Guid applicationId,
        CatalogSearchRequest request,
        CancellationToken cancellationToken);

    Task<CatalogExportResponse?> ExportAsync(
        Guid userId,
        Guid applicationId,
        CatalogExportRequest request,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<CatalogRecentSearch>?> GetRecentSearchesAsync(
        Guid userId,
        Guid applicationId,
        CancellationToken cancellationToken);
    Task<CatalogReferenceDetailResponse?> GetReferenceDetailAsync(Guid userId, Guid applicationId,
        CatalogReferenceDetailRequest request, CancellationToken cancellationToken);
    Task<CatalogReferenceDescriptionUpdateResponse?> UpdateReferenceDescriptionAsync(Guid userId, Guid applicationId,
        CatalogReferenceDescriptionUpdateRequest request, CancellationToken cancellationToken);
    Task<CatalogReferenceCodeUpdateResponse?> UpdateReferenceCodeAsync(Guid userId, Guid applicationId,
        CatalogReferenceCodeUpdateRequest request, CancellationToken cancellationToken) =>
        Task.FromResult<CatalogReferenceCodeUpdateResponse?>(null);
    Task<CatalogInventoryReviewResponse?> ReviewInventoryAsync(Guid userId, Guid applicationId,
        CatalogInventoryReviewRequest request, CancellationToken cancellationToken) =>
        Task.FromResult<CatalogInventoryReviewResponse?>(null);
    Task<CatalogStockBalanceUpdateResponse?> SetStockBalanceAsync(Guid userId, Guid applicationId,
        CatalogStockBalanceUpdateRequest request, CancellationToken cancellationToken);
    Task<CatalogInventoryMobileSqlRow?> ExecuteInventoryMobileActionAsync(Guid userId, Guid applicationId,
        CatalogInventoryMobileSqlRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<CatalogBrand>?> GetBrandsAsync(Guid userId, Guid applicationId, string? search,
        CancellationToken cancellationToken);
    Task<CatalogCostUpdateResponse?> UpdateCostAsync(Guid userId, Guid applicationId, int productId,
        CatalogCostUpdateRequest request, CancellationToken cancellationToken);
    Task<CatalogBrandUpdateResponse?> UpdateBrandAsync(Guid userId, Guid applicationId, int productId,
        CatalogBrandUpdateRequest request, CancellationToken cancellationToken);
    Task<bool?> DeactivateProductAsync(Guid userId, Guid applicationId, int productId,
        CancellationToken cancellationToken);
    Task<CatalogFamilyPriceListsResponse?> GetFamiliesAndPriceListsAsync(Guid userId, Guid applicationId,
        int? familyId, CancellationToken cancellationToken);
    Task<CatalogCreateProductResponse?> CreateProductAsync(Guid userId, Guid applicationId,
        CatalogCreateProductRequest request, CancellationToken cancellationToken);
    Task<CatalogCreateProductResponse?> CreateProductDetailAsync(Guid userId, Guid applicationId,
        CatalogCreateProductDetailRequest request, CancellationToken cancellationToken);
    Task<CatalogAdminPage?> GetAdminBrandsAsync(Guid userId, Guid applicationId, CatalogAdminListRequest request,
        CancellationToken cancellationToken);
    Task<CatalogAdminPage?> GetAdminFamiliesAsync(Guid userId, Guid applicationId, CatalogAdminListRequest request,
        CancellationToken cancellationToken);
    Task<CatalogAdminEntry?> SaveAdminMasterAsync(Guid userId, Guid applicationId, string entity,
        CatalogAdminSaveRequest request, CancellationToken cancellationToken);
    Task<CatalogAdminEntry?> DeactivateAdminMasterAsync(Guid userId, Guid applicationId, string entity,
        CatalogAdminDeactivateRequest request, CancellationToken cancellationToken);
}

public sealed class HinebaCatalogRepository : IHinebaCatalogRepository
{
    private static readonly Guid HinebaCompanyId = Guid.Parse("F0710ED6-B1D7-F111-BF5B-000D3AFBE155");
    private static readonly Guid HinebaApplicationId = Guid.Parse("1F617ABD-04D7-F111-BF5B-000D3AFBE155");
    private static readonly Guid HinebaAppApplicationId = Guid.Parse("ECE928A9-93E3-F111-91F2-000D3AF7A76F");

    private const string AuthorizationSql = """
        SELECT CONVERT(bit, CASE WHEN
            EXISTS (SELECT 1 FROM security.GeneralCompanies WHERE Id=@GeneralCompanyId)
            AND EXISTS (
                SELECT 1
                FROM security.Users u
                JOIN security.ApplicationUsers au ON au.UserId=u.Id
                JOIN security.UserRoles ur ON ur.UserId=u.Id AND ur.ApplicationId=au.ApplicationId
                JOIN security.Roles r ON r.Id=ur.RoleId AND r.ApplicationId=au.ApplicationId
                JOIN security.RoleScreens rs ON rs.RoleId=r.Id
                JOIN security.Screens s ON s.Id=rs.ScreenId AND s.ApplicationId=au.ApplicationId
                WHERE u.Id=@UserId AND au.ApplicationId=@ApplicationId AND au.IsActive=1
                    AND u.IsActive=1 AND u.IsBlocked=0 AND u.IsDeleted=0
                    AND s.Code=N'ConsultaCatalogo' AND s.IsActive=1
                    AND (@RequireAdmin=0 OR r.Name=N'HINADMIN')
            )
            THEN 1 ELSE 0 END);
        """;

    private const string ManagementAuthorizationSql = """
        SELECT CONVERT(bit, CASE WHEN
            EXISTS (SELECT 1 FROM security.GeneralCompanies WHERE Id=@GeneralCompanyId)
            AND EXISTS (
                SELECT 1 FROM security.Users u
                JOIN security.ApplicationUsers au ON au.UserId=u.Id AND au.IsActive=1
                JOIN security.Applications a ON a.Id=au.ApplicationId AND a.Code=N'HINEBA' AND a.IsActive=1
                JOIN security.CompanyApplications ca ON ca.ApplicationId=a.Id AND ca.GeneralCompanyId=@GeneralCompanyId AND ca.IsActive=1
                WHERE u.Id=@UserId AND a.Id=@ApplicationId AND u.IsActive=1 AND u.IsBlocked=0 AND u.IsDeleted=0)
            AND EXISTS (
                SELECT 1 FROM security.UserRoles ur
                JOIN security.Roles r ON r.Id=ur.RoleId AND r.ApplicationId=ur.ApplicationId AND r.Name=N'HINADMIN'
                WHERE ur.UserId=@UserId AND ur.ApplicationId=@ApplicationId)
            AND EXISTS (
                SELECT 1 FROM security.UserRoles ur
                JOIN security.Roles r ON r.Id=ur.RoleId AND r.ApplicationId=ur.ApplicationId
                JOIN security.RoleScreens rs ON rs.RoleId=r.Id
                JOIN security.Screens s ON s.Id=rs.ScreenId AND s.ApplicationId=@ApplicationId
                WHERE ur.UserId=@UserId AND ur.ApplicationId=@ApplicationId AND s.Code=N'ConsultaCatalogo' AND s.IsActive=1)
            THEN 1 ELSE 0 END);
        """;

    private readonly string _connectionString;
    private readonly ILogger<HinebaCatalogRepository> _logger;

    public HinebaCatalogRepository(IConfiguration configuration, ILogger<HinebaCatalogRepository> logger)
    {
        _connectionString = configuration["Sql:ConnectionString"]
            ?? configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Missing API SQL connection configuration.");
        _logger = logger;
    }

    public async Task<CatalogSearchResponse?> SearchAsync(
        Guid userId,
        Guid applicationId,
        CatalogSearchRequest request,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
            return null;

        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            var command = new CommandDefinition(
                "[INVENTORY].[Catalog_Search]",
                new
                {
                    GeneralCompanyId = (Guid?)null,
                    UserId = userId,
                    ApplicationId = applicationId,
                    ModoConsulta = request.ModoConsulta,
                    Text = request.Texto,
                    FamilyId = request.FamilyId,
                    BrandId = request.BrandId,
                    SoloVariasOpciones = request.SoloVariasOpciones,
                    SoloConCosto = request.SoloConCosto,
                    Activo = request.Activo,
                    SoloInventarioPendiente = request.SoloInventarioPendiente,
                    Pagina = request.Pagina,
                    TamanoPagina = request.TamanoPagina,
                    RegistrarBusqueda = request.RegistrarBusqueda
                },
                commandType: CommandType.StoredProcedure,
                commandTimeout: 30,
                cancellationToken: cancellationToken);

            using var results = await connection.QueryMultipleAsync(command);
            var summary = await results.ReadSingleAsync<CatalogSummaryRow>();
            var families = (await results.ReadAsync<CatalogNamedId>()).AsList();
            var brands = (await results.ReadAsync<CatalogNamedId>()).AsList();
            var pagination = await results.ReadSingleAsync<CatalogPaginationRow>();
            var groups = (await results.ReadAsync<CatalogGroupRow>()).AsList();
            var groupFamilies = (await results.ReadAsync<CatalogFacetRow>()).AsList();
            var groupBrands = (await results.ReadAsync<CatalogFacetRow>()).AsList();
            var pendingMovements = (await results.ReadAsync<CatalogPendingMovementRow>()).AsList();

            return CatalogSearchResponseMapper.Map(
                summary,
                families,
                brands,
                pagination,
                groups,
                groupFamilies,
                groupBrands,
                pendingMovements,
                request);
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped))
        {
            LogReadAuthorizationFailure("INVENTORY.Catalog_Search", exception, mapped);
            throw mapped;
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            throw new HinebaCatalogUnavailableException();
        }
    }

    public async Task<CatalogExportResponse?> ExportAsync(
        Guid userId,
        Guid applicationId,
        CatalogExportRequest request,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsHinebaApplication(applicationId))
            return null;

        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            if (!await HasCatalogAccessAsync(connection, userId, cancellationToken))
                return null;

            var command = new CommandDefinition(
                "[INVENTORY].[Catalog_Export]",
                new
                {
                    GeneralCompanyId = HinebaCompanyId,
                    UserId = userId,
                    ModoConsulta = request.ModoConsulta,
                    Text = request.Texto,
                    FamilyId = request.FamilyId,
                    BrandId = request.BrandId,
                    SoloVariasOpciones = request.SoloVariasOpciones,
                    SoloConCosto = request.SoloConCosto,
                    Activo = request.Activo,
                    SoloInventarioPendiente = request.SoloInventarioPendiente
                },
                commandType: CommandType.StoredProcedure,
                commandTimeout: 60,
                cancellationToken: cancellationToken);

            var rows = (await connection.QueryAsync<CatalogExportRow>(command)).AsList();
            return new CatalogExportResponse(rows.Count, rows);
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            throw new HinebaCatalogUnavailableException();
        }
    }

    public async Task<IReadOnlyList<CatalogRecentSearch>?> GetRecentSearchesAsync(
        Guid userId,
        Guid applicationId,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
            return null;

        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            var command = new CommandDefinition(
                "[INVENTORY].[Catalog_GetRecentSearches]",
                new { GeneralCompanyId = (Guid?)null, UserId = userId, ApplicationId = applicationId },
                commandType: CommandType.StoredProcedure,
                commandTimeout: 30,
                cancellationToken: cancellationToken);
            var rows = await connection.QueryAsync<CatalogRecentSearchRow>(command);
            return rows.Select(CatalogSearchResponseMapper.Map).ToArray();
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped))
        {
            LogReadAuthorizationFailure("INVENTORY.Catalog_GetRecentSearches", exception, mapped);
            throw mapped;
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            throw new HinebaCatalogUnavailableException();
        }
    }

    public async Task<CatalogReferenceDetailResponse?> GetReferenceDetailAsync(
        Guid userId, Guid applicationId, CatalogReferenceDetailRequest request, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty) return null;
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            var canEdit = IsHinebaApplication(applicationId) && request.Alcance == "resultado"
                && await HasCatalogAccessAsync(connection, userId, cancellationToken, requireAdmin: true);
            var criteria = request.Criterios;
            var command = new CommandDefinition("[INVENTORY].[Catalog_GetReferenceDetail]", new
            {
                GeneralCompanyId = (Guid?)null, UserId = userId, ApplicationId = applicationId,
                PartCode = request.Codigo,
                Description = request.Descripcion, Scope = request.Alcance, Text = criteria?.Texto,
                FamilyId = criteria?.FamilyId, BrandId = criteria?.BrandId,
                SoloVariasOpciones = criteria?.SoloVariasOpciones ?? false,
                SoloConCosto = criteria?.SoloConCosto ?? false, Activo = criteria?.Activo ?? true,
                SoloInventarioPendiente = criteria?.SoloInventarioPendiente ?? false,
                ModoConsulta = criteria?.ModoConsulta ?? "inicial"
            }, commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: cancellationToken);
            using var results = await connection.QueryMultipleAsync(command);
            var header = await results.ReadSingleAsync<CatalogReferenceDetailHeaderRow>();
            var rows = (await results.ReadAsync<CatalogReferenceDetailPriceRow>()).AsList();
            var options = rows.GroupBy(row => row.ProductId).Select(group =>
            {
                var first = group.First();
                var priced = group.FirstOrDefault(row => row.PriceId.HasValue);
                var prices = group.Select(row => new CatalogReferencePrice(
                    row.PriceId, row.PriceListId, row.Lista, row.Factor, row.IncludesVat,
                    row.Price, AsUtc(row.ValidFrom), AsUtc(row.ValidTo))).ToArray();
                return new CatalogReferenceOption(first.ProductId, first.BrandId, first.Marca, header.Descripcion,
                    first.FamilyId, priced?.Cost, priced?.CostWithTax, first.OnHandQuantity, first.ProductoActivo,
                    canEdit && first.ProductoActivo, prices);
            }).ToArray();
            return new CatalogReferenceDetailResponse(header.Codigo, header.Descripcion,
                header.TotalOpciones, header.TotalMarcas, header.ProductFamilyId, header.GeneralQuantity, options);
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped))
        {
            LogReadAuthorizationFailure("INVENTORY.Catalog_GetReferenceDetail", exception, mapped);
            throw mapped;
        }
        catch (Exception exception) when (IsDatabaseFailure(exception)) { throw new HinebaCatalogUnavailableException(); }
    }

    public async Task<CatalogReferenceDescriptionUpdateResponse?> UpdateReferenceDescriptionAsync(
        Guid userId, Guid applicationId, CatalogReferenceDescriptionUpdateRequest request,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsHinebaApplication(applicationId)) return null;
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            if (!await HasCatalogAccessAsync(connection, userId, cancellationToken, requireAdmin: true)) return null;
            var row = await connection.QuerySingleAsync<CatalogReferenceDescriptionUpdateRow>(new CommandDefinition(
                "[INVENTORY].[Catalog_SetReferenceDescription]",
                new
                {
                    GeneralCompanyId = HinebaCompanyId,
                    UserId = userId,
                    PartCode = request.Codigo!.Trim(),
                    FamilyId = request.FamilyId!.Value,
                    Description = request.Descripcion!.Trim()
                },
                commandType: CommandType.StoredProcedure, commandTimeout: 30,
                cancellationToken: cancellationToken));
            return new CatalogReferenceDescriptionUpdateResponse(row.Codigo, row.FamilyId,
                row.Descripcion, row.ProductosActualizados);
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped)) { throw mapped; }
        catch (Exception exception) when (IsDatabaseFailure(exception)) { throw new HinebaCatalogUnavailableException(); }
    }

    public async Task<CatalogReferenceCodeUpdateResponse?> UpdateReferenceCodeAsync(
        Guid userId, Guid applicationId, CatalogReferenceCodeUpdateRequest request, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsHinebaApplication(applicationId)) return null;
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            if (!await HasCatalogAccessAsync(connection, userId, cancellationToken, requireAdmin: true)) return null;
            var row = await connection.QuerySingleAsync<CatalogReferenceCodeUpdateRow>(new CommandDefinition(
                "[INVENTORY].[Catalog_SetReferenceCode]",
                new { GeneralCompanyId = HinebaCompanyId, UserId = userId, PartCode = request.Codigo!.Trim(),
                    FamilyId = request.FamilyId!.Value, NewPartCode = request.NuevoCodigo!.Trim() },
                commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: cancellationToken));
            return new CatalogReferenceCodeUpdateResponse(row.Codigo, row.FamilyId, row.NuevoCodigo, row.ProductosActualizados);
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped)) { throw mapped; }
        catch (Exception exception) when (IsDatabaseFailure(exception)) { throw new HinebaCatalogUnavailableException(); }
    }

    public async Task<CatalogInventoryReviewResponse?> ReviewInventoryAsync(
        Guid userId, Guid applicationId, CatalogInventoryReviewRequest request, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsHinebaApplication(applicationId)) return null;
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            if (!await HasCatalogAccessAsync(connection, userId, cancellationToken, requireAdmin: true)) return null;
            var idsJson = System.Text.Json.JsonSerializer.Serialize(request.MovementIds);
            var row = await connection.QuerySingleAsync<CatalogInventoryReviewRow>(new CommandDefinition(
                "[INVENTORY].[Catalog_ReviewStockMovements]",
                new { GeneralCompanyId = HinebaCompanyId, UserId = userId, PartCode = request.Codigo!.Trim(), MovementIdsJson = idsJson },
                commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: cancellationToken));
            return new CatalogInventoryReviewResponse(row.Codigo, row.MovimientosRevisados, row.ReviewedAt);
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped)) { throw mapped; }
        catch (Exception exception) when (IsDatabaseFailure(exception)) { throw new HinebaCatalogUnavailableException(); }
    }

    public async Task<CatalogStockBalanceUpdateResponse?> SetStockBalanceAsync(
        Guid userId, Guid applicationId, CatalogStockBalanceUpdateRequest request, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsHinebaApplication(applicationId)) return null;
        try
        {
            await using var connection = await OpenInventoryConnectionAsync(cancellationToken);
            // El SP revalida usuario, empresa, aplicacion y HINADMIN; sus errores conservan el 403.
            using var sqlTiming = InventoryTiming.Measure(_logger, "sql.web.apply");

            var command = new CommandDefinition("[INVENTORY].[Catalog_SetStockBalance]", new
            {
                GeneralCompanyId = HinebaCompanyId,
                UserId = userId,
                ProductId = request.ProductId!.Value,
                ExpectedOnHandQuantity = request.ExpectedOnHandQuantity!.Value,
                TargetOnHandQuantity = request.TargetOnHandQuantity!.Value,
                OperationId = request.OperationId!.Value
            }, commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: cancellationToken);
            var row = await connection.QuerySingleAsync<CatalogStockBalanceUpdateRow>(command);
            return CatalogStockBalanceResponseMapper.Map(row, request);
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped)) { throw mapped; }
        catch (Exception exception) when (IsDatabaseFailure(exception)) { throw new HinebaCatalogUnavailableException(); }
    }

    public async Task<CatalogInventoryMobileSqlRow?> ExecuteInventoryMobileActionAsync(
        Guid userId, Guid applicationId, CatalogInventoryMobileSqlRequest request,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsHinebaAppApplication(applicationId)) return null;
        try
        {
            await using var connection = await OpenInventoryConnectionAsync(cancellationToken);
            // Cada fase conserva la autorizacion vigente del SP y sus validaciones de lease.
            using var sqlTiming = InventoryTiming.Measure(_logger, "sql.mobile." + InventoryTiming.MobileStage(request.MobileAction));

            return await connection.QuerySingleAsync<CatalogInventoryMobileSqlRow>(new CommandDefinition(
                "[INVENTORY].[Catalog_SetStockBalance]",
                new
                {
                    GeneralCompanyId = HinebaCompanyId,
                    UserId = userId,
                    ApplicationId = HinebaAppApplicationId,
                    request.ProductId,
                    request.ExpectedOnHandQuantity,
                    request.TargetOnHandQuantity,
                    request.OperationId,
                    request.MobileAction,
                    request.HasPhoto,
                    PhotoSha256 = request.PhotoSha256,
                    request.SmallImagePath,
                    request.LargeImagePath,
                    request.LeaseToken,
                    request.LeaseGeneration
                },
                commandType: CommandType.StoredProcedure,
                commandTimeout: 30,
                cancellationToken: cancellationToken));
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped)) { throw mapped; }
        catch (Exception exception) when (IsDatabaseFailure(exception)) { throw new HinebaCatalogUnavailableException(); }
    }

    public async Task<IReadOnlyList<CatalogBrand>?> GetBrandsAsync(
        Guid userId, Guid applicationId, string? search, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsHinebaApplication(applicationId)) return null;
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            if (!await HasCatalogAccessAsync(connection, userId, cancellationToken)) return null;
            var rows = await connection.QueryAsync<CatalogBrandRow>(new CommandDefinition(
                "[INVENTORY].[Catalog_ListBrands]", new
                {
                    GeneralCompanyId = HinebaCompanyId, UserId = userId,
                    Search = string.IsNullOrWhiteSpace(search) ? null : search.Trim()
                }, commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: cancellationToken));
            return rows.Select(row => new CatalogBrand(row.Id, row.Nombre, row.Descripcion)).ToArray();
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped)) { throw mapped; }
        catch (Exception exception) when (IsDatabaseFailure(exception)) { throw new HinebaCatalogUnavailableException(); }
    }

    public async Task<CatalogCostUpdateResponse?> UpdateCostAsync(
        Guid userId, Guid applicationId, int productId, CatalogCostUpdateRequest request, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsHinebaApplication(applicationId)) return null;
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            if (!await HasCatalogAccessAsync(connection, userId, cancellationToken, requireAdmin: true)) return null;
            var expected = new DataTable();
            expected.Columns.Add("PriceId", typeof(int));
            expected.Columns.Add("ExpectedCost", typeof(decimal));
            expected.Columns.Add("ExpectedPrice", typeof(decimal));
            foreach (var row in request.PreciosEsperados!)
                expected.Rows.Add(row.PriceId!.Value, row.Cost!.Value, row.Price!.Value);
            var parameters = new DynamicParameters();
            parameters.Add("GeneralCompanyId", HinebaCompanyId);
            parameters.Add("UserId", userId);
            parameters.Add("ProductId", productId);
            parameters.Add("NewCost", request.Cost!.Value);
            parameters.Add("Expected", expected.AsTableValuedParameter("INVENTORY.CatalogExpectedPrices"));
            var rows = (await connection.QueryAsync<CatalogCostUpdateRow>(new CommandDefinition(
                "[INVENTORY].[Catalog_UpdateProductCost]", parameters, commandType: CommandType.StoredProcedure,
                commandTimeout: 30, cancellationToken: cancellationToken))).ToArray();
            return new CatalogCostUpdateResponse(productId, rows);
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped)) { throw mapped; }
        catch (Exception exception) when (IsDatabaseFailure(exception)) { throw new HinebaCatalogUnavailableException(); }
    }

    public async Task<CatalogBrandUpdateResponse?> UpdateBrandAsync(
        Guid userId, Guid applicationId, int productId, CatalogBrandUpdateRequest request, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsHinebaApplication(applicationId)) return null;
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            if (!await HasCatalogAccessAsync(connection, userId, cancellationToken, requireAdmin: true)) return null;
            var availableBrands = await connection.QueryAsync<CatalogBrandRow>(new CommandDefinition(
                "[INVENTORY].[Catalog_ListBrands]", new
                {
                    GeneralCompanyId = HinebaCompanyId, UserId = userId, Search = (string?)null
                }, commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: cancellationToken));
            var selectedBrand = availableBrands.SingleOrDefault(item => item.Id == request.BrandId!.Value)
                ?? throw new HinebaCatalogOperationException("NOT_FOUND", "La marca no está disponible.", 404);
            var row = await connection.QuerySingleAsync<CatalogBrandUpdateRow>(new CommandDefinition(
                "[INVENTORY].[Catalog_UpdateProductBrand]", new
                {
                    GeneralCompanyId = HinebaCompanyId, UserId = userId, ProductId = productId,
                    BrandId = request.BrandId!.Value, ExpectedBrandId = request.BrandIdEsperado!.Value
                }, commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: cancellationToken));
            return new CatalogBrandUpdateResponse(row.ProductId, row.BrandId, selectedBrand.Nombre);
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped)) { throw mapped; }
        catch (Exception exception) when (IsDatabaseFailure(exception)) { throw new HinebaCatalogUnavailableException(); }
    }

    public async Task<bool?> DeactivateProductAsync(
        Guid userId, Guid applicationId, int productId, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsHinebaApplication(applicationId)) return null;
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            if (!await HasCatalogAccessAsync(connection, userId, cancellationToken, requireAdmin: true)) return null;

            _ = await connection.QuerySingleAsync<CatalogProductDeactivationRow>(new CommandDefinition(
                "[INVENTORY].[Catalog_DeactivateProduct]",
                new { GeneralCompanyId = HinebaCompanyId, UserId = userId, ProductId = productId },
                commandType: CommandType.StoredProcedure,
                commandTimeout: 30,
                cancellationToken: cancellationToken));
            return true;
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped)) { throw mapped; }
        catch (Exception exception) when (IsDatabaseFailure(exception)) { throw new HinebaCatalogUnavailableException(); }
    }

    public async Task<CatalogFamilyPriceListsResponse?> GetFamiliesAndPriceListsAsync(
        Guid userId, Guid applicationId, int? familyId, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsHinebaApplication(applicationId)) return null;
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            if (!await HasCatalogAccessAsync(connection, userId, cancellationToken)) return null;
            using var results = await connection.QueryMultipleAsync(new CommandDefinition(
                "[INVENTORY].[Catalog_ListFamiliesAndPriceLists]",
                new { GeneralCompanyId = HinebaCompanyId, UserId = userId, FamilyId = familyId },
                commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: cancellationToken));
            var families = (await results.ReadAsync<CatalogFamilyRow>())
                .Select(row => new CatalogFamily(row.FamilyId, row.Nombre, row.Descripcion)).ToArray();
            var lists = (await results.ReadAsync<CatalogPriceListRow>())
                .Select(row => new CatalogPriceList(row.PriceListId, row.Nombre, row.Factor, row.IncludesVat)).ToArray();
            return new CatalogFamilyPriceListsResponse(families, lists);
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped)) { throw mapped; }
        catch (Exception exception) when (IsDatabaseFailure(exception)) { throw new HinebaCatalogUnavailableException(); }
    }

    public async Task<CatalogAdminPage?> GetAdminBrandsAsync(
        Guid userId, Guid applicationId, CatalogAdminListRequest request, CancellationToken cancellationToken) =>
        await GetAdminPageAsync(userId, applicationId, request, "[INVENTORY].[Catalog_AdminListBrands]", cancellationToken);

    public async Task<CatalogAdminPage?> GetAdminFamiliesAsync(
        Guid userId, Guid applicationId, CatalogAdminListRequest request, CancellationToken cancellationToken) =>
        await GetAdminPageAsync(userId, applicationId, request, "[INVENTORY].[Catalog_AdminListFamilies]", cancellationToken);

    private async Task<CatalogAdminPage?> GetAdminPageAsync(Guid userId, Guid applicationId,
        CatalogAdminListRequest request, string procedure, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsHinebaApplication(applicationId)) return null;
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            if (!await HasCatalogAccessAsync(connection, userId, cancellationToken)) return null;
            return await ReadAdminPageAsync(connection, userId, procedure, request, cancellationToken);
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped)) { throw mapped; }
        catch (Exception exception) when (IsDatabaseFailure(exception)) { throw new HinebaCatalogUnavailableException(); }
    }

    public async Task<CatalogAdminEntry?> SaveAdminMasterAsync(Guid userId, Guid applicationId, string entity,
        CatalogAdminSaveRequest request, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsHinebaApplication(applicationId)) return null;
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            if (!await HasCatalogManagementAccessAsync(connection, userId, applicationId, cancellationToken)) return null;
            var parameters = new DynamicParameters();
            parameters.Add("GeneralCompanyId", HinebaCompanyId);
            parameters.Add("UserId", userId);
            parameters.Add("Entity", entity);
            parameters.Add("Name", request.Nombre!.Trim());
            parameters.Add("Id", request.Id);
            parameters.Add("Description", request.Descripcion);
            parameters.Add("IsActive", request.Estado!.Value);
            parameters.Add("ExpectedLastModifiedAtUtc", request.ExpectedLastModifiedAtUtc?.UtcDateTime,
                DbType.DateTime2, scale: 7);
            var saved = await connection.QuerySingleAsync<CatalogAdminSavedRow>(new CommandDefinition(
                "[INVENTORY].[Catalog_SaveMaster]", parameters, commandType: CommandType.StoredProcedure,
                commandTimeout: 30, cancellationToken: cancellationToken));
            return await ReadAdminEntryByIdAsync(connection, userId, entity, saved.Id, cancellationToken)
                ?? throw new HinebaCatalogUnavailableException();
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped)) { throw mapped; }
        catch (Exception exception) when (IsDatabaseFailure(exception)) { throw new HinebaCatalogUnavailableException(); }
    }

    public async Task<CatalogAdminEntry?> DeactivateAdminMasterAsync(Guid userId, Guid applicationId, string entity,
        CatalogAdminDeactivateRequest request, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsHinebaApplication(applicationId)) return null;
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            if (!await HasCatalogManagementAccessAsync(connection, userId, applicationId, cancellationToken)) return null;
            var parameters = new DynamicParameters();
            parameters.Add("GeneralCompanyId", HinebaCompanyId);
            parameters.Add("UserId", userId);
            parameters.Add("Entity", entity);
            parameters.Add("Id", request.Id!.Value);
            parameters.Add("ExpectedLastModifiedAtUtc", request.ExpectedLastModifiedAtUtc?.UtcDateTime,
                DbType.DateTime2, scale: 7);
            var saved = await connection.QuerySingleAsync<CatalogAdminSavedRow>(new CommandDefinition(
                "[INVENTORY].[Catalog_DeactivateMaster]", parameters, commandType: CommandType.StoredProcedure,
                commandTimeout: 30, cancellationToken: cancellationToken));
            return await ReadAdminEntryByIdAsync(connection, userId, entity, saved.Id, cancellationToken)
                ?? throw new HinebaCatalogUnavailableException();
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped)) { throw mapped; }
        catch (Exception exception) when (IsDatabaseFailure(exception)) { throw new HinebaCatalogUnavailableException(); }
    }

    private static async Task<CatalogAdminPage> ReadAdminPageAsync(SqlConnection connection, Guid userId,
        string procedure, CatalogAdminListRequest request, CancellationToken cancellationToken)
    {
        var page = request.Pagina!.Value;
        var parameters = new
        {
            GeneralCompanyId = HinebaCompanyId,
            UserId = userId,
            Search = string.IsNullOrWhiteSpace(request.Busqueda) ? null : request.Busqueda.Trim(),
            Status = request.Estado,
            Page = page,
            PageSize = request.TamanoPagina!.Value
        };
        CatalogAdminPageHeader header;
        List<CatalogAdminEntryRow> rows;
        using (var results = await connection.QueryMultipleAsync(new CommandDefinition(procedure, parameters,
            commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: cancellationToken)))
        {
            header = await results.ReadSingleAsync<CatalogAdminPageHeader>();
            rows = (await results.ReadAsync<CatalogAdminEntryRow>()).AsList();
        }
        var totalPages = header.TotalFiltrado == 0 ? 0 : (int)Math.Ceiling((double)header.TotalFiltrado / request.TamanoPagina.Value);
        var effectivePage = totalPages == 0 ? 1 : Math.Min(page, totalPages);
        if (effectivePage != page)
        {
            using var results = await connection.QueryMultipleAsync(new CommandDefinition(procedure,
                new
                {
                    GeneralCompanyId = HinebaCompanyId,
                    UserId = userId,
                    Search = string.IsNullOrWhiteSpace(request.Busqueda) ? null : request.Busqueda.Trim(),
                    Status = request.Estado,
                    Page = effectivePage,
                    PageSize = request.TamanoPagina.Value
                }, commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: cancellationToken));
            header = await results.ReadSingleAsync<CatalogAdminPageHeader>();
            rows = (await results.ReadAsync<CatalogAdminEntryRow>()).AsList();
        }
        return CatalogAdminMapper.Map(header, rows, effectivePage, request.TamanoPagina.Value);
    }

    private static async Task<CatalogAdminEntry?> ReadAdminEntryByIdAsync(SqlConnection connection, Guid userId,
        string entity, int? id, CancellationToken cancellationToken)
    {
        var procedure = entity == "Marca"
            ? "[INVENTORY].[Catalog_AdminListBrands]"
            : "[INVENTORY].[Catalog_AdminListFamilies]";
        var totalPages = 1;
        for (var page = 1; page <= totalPages; page++)
        {
            using var results = await connection.QueryMultipleAsync(new CommandDefinition(procedure,
                new { GeneralCompanyId = HinebaCompanyId, UserId = userId, Search = (string?)null,
                    Status = "Todos", Page = page, PageSize = 100 },
                commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: cancellationToken));
            var header = await results.ReadSingleAsync<CatalogAdminPageHeader>();
            totalPages = Math.Max(1, (int)Math.Ceiling((double)header.Total / 100));
            var rows = await results.ReadAsync<CatalogAdminEntryRow>();
            var matching = rows.FirstOrDefault(row => row.Id == id);
            if (matching is not null)
                return new CatalogAdminEntry(matching.Id, matching.Nombre, matching.Descripcion,
                    matching.ReferenciasAsociadas, matching.Activo ? "Activa" : "Baja lógica", matching.UltimaModificacionUtc is null
                        ? null
                        : new DateTimeOffset(DateTime.SpecifyKind(matching.UltimaModificacionUtc.Value, DateTimeKind.Utc)));
        }
        return null;
    }

    private static async Task<bool> HasCatalogManagementAccessAsync(SqlConnection connection, Guid userId,
        Guid applicationId, CancellationToken cancellationToken) =>
        await connection.ExecuteScalarAsync<bool>(new CommandDefinition(ManagementAuthorizationSql,
            new { GeneralCompanyId = HinebaCompanyId, UserId = userId, ApplicationId = applicationId },
            commandTimeout: 15, cancellationToken: cancellationToken));

    public async Task<CatalogCreateProductResponse?> CreateProductAsync(
        Guid userId, Guid applicationId, CatalogCreateProductRequest request, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsHinebaApplication(applicationId)) return null;
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            if (!await HasCatalogAccessAsync(connection, userId, cancellationToken, requireAdmin: true)) return null;
            var priceListIds = new DataTable();
            priceListIds.Columns.Add("PriceListId", typeof(int));
            foreach (var id in request.PriceListIds!) priceListIds.Rows.Add(id);
            var parameters = new DynamicParameters();
            parameters.Add("GeneralCompanyId", HinebaCompanyId);
            parameters.Add("UserId", userId);
            parameters.Add("PartCode", request.CodigoBusqueda);
            parameters.Add("Description", request.DescripcionPrincipal);
            parameters.Add("FamilyId", request.FamilyId!.Value);
            parameters.Add("BrandId", request.BrandId!.Value);
            parameters.Add("Cost", request.Cost!.Value);
            parameters.Add("PriceListIds", priceListIds.AsTableValuedParameter("INVENTORY.CatalogPriceListIds"));
            var rows = await connection.QueryAsync<CatalogCreateProductRow>(new CommandDefinition(
                "[INVENTORY].[Catalog_CreateProduct]", parameters, commandType: CommandType.StoredProcedure,
                commandTimeout: 30, cancellationToken: cancellationToken));
            return MapCreatedProduct(rows);
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped)) { throw mapped; }
        catch (Exception exception) when (IsDatabaseFailure(exception)) { throw new HinebaCatalogUnavailableException(); }
    }

    public async Task<CatalogCreateProductResponse?> CreateProductDetailAsync(
        Guid userId, Guid applicationId, CatalogCreateProductDetailRequest request, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsHinebaApplication(applicationId)) return null;
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            if (!await HasCatalogAccessAsync(connection, userId, cancellationToken, requireAdmin: true)) return null;
            var rows = await connection.QueryAsync<CatalogCreateProductRow>(new CommandDefinition(
                "[INVENTORY].[Catalog_CreateProductDetail]",
                new
                {
                    GeneralCompanyId = HinebaCompanyId, UserId = userId,
                    PartCode = request.CodigoBusqueda, Description = request.DescripcionPrincipal,
                    BrandId = request.BrandId!.Value, Cost = request.Cost!.Value
                }, commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: cancellationToken));
            return MapCreatedProduct(rows);
        }
        catch (SqlException exception) when (TryMapSqlFailure(exception, out var mapped)) { throw mapped; }
        catch (Exception exception) when (IsDatabaseFailure(exception)) { throw new HinebaCatalogUnavailableException(); }
    }

    private static CatalogCreateProductResponse MapCreatedProduct(IEnumerable<CatalogCreateProductRow> source)
    {
        var rows = source.ToArray();
        if (rows.Length == 0) throw new DataException("Creation procedure returned no result rows.");
        var first = rows[0];
        return new CatalogCreateProductResponse(first.ProductFamilyId, first.ProductId, first.FamilyId,
            first.BrandId, first.CodigoBusqueda, first.DescripcionPrincipal,
            rows.Select(row => new CatalogCreatePrice(row.PriceId, row.PriceListId, row.Factor,
                row.IncludesVat, row.Cost, row.CostWithTax, row.Price)).ToArray());
    }

    private async Task<SqlConnection> OpenInventoryConnectionAsync(CancellationToken cancellationToken)
    {
        using var timing = InventoryTiming.Measure(_logger, "sql.open");
        return await OpenConnectionAsync(cancellationToken);
    }

    private async Task<SqlConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static async Task<bool> HasCatalogAccessAsync(
        SqlConnection connection,
        Guid userId,
        CancellationToken cancellationToken,
        bool requireAdmin = false)
    {
        var command = new CommandDefinition(
            AuthorizationSql,
            new { GeneralCompanyId = HinebaCompanyId, UserId = userId, ApplicationId = HinebaApplicationId, RequireAdmin = requireAdmin },
            commandTimeout: 15,
            cancellationToken: cancellationToken);
        return await connection.ExecuteScalarAsync<bool>(command);
    }

    private static bool IsHinebaApplication(Guid applicationId) =>
        applicationId != Guid.Empty && applicationId == HinebaApplicationId;

    private static bool IsHinebaAppApplication(Guid applicationId) =>
        applicationId != Guid.Empty && applicationId == HinebaAppApplicationId;

    private static DateTimeOffset? AsUtc(DateTime? value) => value.HasValue
        ? new DateTimeOffset(DateTime.SpecifyKind(value.Value, DateTimeKind.Utc))
        : null;

    private static bool IsDatabaseFailure(Exception exception) =>
        exception is DbException or DataException or TimeoutException or InvalidOperationException;

    private static bool TryMapSqlFailure(SqlException exception, out HinebaCatalogOperationException mapped)
    {
        var result = HinebaCatalogSqlErrorMapper.Map(exception.Number);
        if (result is null)
        {
            mapped = null!;
            return false;
        }
        mapped = result;
        return true;
    }

    private void LogReadAuthorizationFailure(
        string procedureName,
        SqlException exception,
        HinebaCatalogOperationException mapped)
    {
        if (mapped.StatusCode == StatusCodes.Status403Forbidden)
            _logger.LogWarning(
                "Catalog read denied by stored procedure {ProcedureName}; SQL error number {SqlErrorNumber}.",
                procedureName,
                exception.Number);
    }
}

public sealed record CatalogAdminSavedRow(int Id, string Nombre, string? Descripcion, bool Activo, DateTime? UltimaModificacionUtc);
public sealed record CatalogBrandUpdateRow(int ProductId, int BrandId);
public sealed record CatalogProductDeactivationRow(int ProductId, bool IsActive, DateTime ChangedAtUtc);

public sealed class HinebaCatalogUnavailableException : Exception
{
    public HinebaCatalogUnavailableException() : base("HINEBA catalog storage is unavailable.") { }
}
