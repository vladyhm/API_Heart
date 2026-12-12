using System.IdentityModel.Tokens.Jwt;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Globalization;
using System.Text.Json;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.HinebaCatalog;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Mantarraya.Auth.Api.Controllers;

[ApiController]
[Authorize]
[ApiExplorerSettings(GroupName = "RAG-INVENTORY")]
[Route("api/hineba/catalogo")]
public sealed class HinebaCatalogController(
    IHinebaCatalogRepository repository,
    ILogger<HinebaCatalogController> logger) : ControllerBase
{
    [HttpPost("consultar", Name = "consultarCatalogo")]
    [ProducesResponseType(typeof(CatalogSearchResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CatalogSearchResponse>> Search(
        [FromBody] CatalogSearchRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId))
            return Unauthorized();
        if (!HasOnlyQueryParameters()) return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));

        try
        {
            var response = await repository.SearchAsync(userId, applicationId, request, cancellationToken);
            return response is null ? Forbid() : Ok(response);
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new CatalogApiError("UNAVAILABLE", "El catálogo no está disponible temporalmente."));
        }
    }

    [HttpPost("exportar", Name = "exportarCatalogo")]
    [ProducesResponseType(typeof(CatalogExportResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CatalogExportResponse>> Export(
        [FromBody] CatalogExportRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId))
            return Unauthorized();
        if (!HasOnlyQueryParameters())
            return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));

        try
        {
            var response = await repository.ExportAsync(userId, applicationId, request, cancellationToken);
            return response is null ? Forbid() : Ok(response);
        }
        catch (HinebaCatalogUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new CatalogApiError("UNAVAILABLE", "El catálogo no está disponible temporalmente."));
        }
    }

    [HttpGet("busquedas-recientes", Name = "listarBusquedasRecientes")]
    [ProducesResponseType(typeof(IReadOnlyList<CatalogRecentSearch>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<IReadOnlyList<CatalogRecentSearch>>> GetRecentSearches(
        CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId))
            return Unauthorized();
        if (!HasOnlyQueryParameters()) return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));

        try
        {
            var response = await repository.GetRecentSearchesAsync(userId, applicationId, cancellationToken);
            return response is null ? Forbid() : Ok(response);
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new CatalogApiError("UNAVAILABLE", "El catálogo no está disponible temporalmente."));
        }
    }

    [HttpPost("referencias/detalle", Name = "obtenerDetalleReferencia")]
    [ProducesResponseType(typeof(CatalogReferenceDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CatalogReferenceDetailResponse>> GetReferenceDetail(
        [FromBody] CatalogReferenceDetailRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId)) return Unauthorized();
        if (!HasOnlyQueryParameters()) return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));
        try
        {
            var response = await repository.GetReferenceDetailAsync(userId, applicationId, request, cancellationToken);
            return response is null ? Forbid() : Ok(response);
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException) { return Unavailable(); }
    }

    [HttpPut("referencias/descripcion-principal", Name = "actualizarDescripcionPrincipalReferencia")]
    [Authorize(Roles = "HINADMIN")]
    [ProducesResponseType(typeof(CatalogReferenceDescriptionUpdateResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CatalogReferenceDescriptionUpdateResponse>> UpdateReferenceDescription(
        [FromBody] CatalogReferenceDescriptionUpdateRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId)) return Unauthorized();
        if (!HasOnlyQueryParameters())
            return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));
        try
        {
            var response = await repository.UpdateReferenceDescriptionAsync(userId, applicationId, request, cancellationToken);
            return response is null ? Forbid() : Ok(response);
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException) { return Unavailable(); }
    }

    [HttpPut("referencias/codigo", Name = "actualizarCodigoReferencia")]
    [Authorize(Roles = "HINADMIN")]
    [ProducesResponseType(typeof(CatalogReferenceCodeUpdateResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CatalogReferenceCodeUpdateResponse>> UpdateReferenceCode(
        [FromBody] CatalogReferenceCodeUpdateRequest request, CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId)) return Unauthorized();
        if (!HasOnlyQueryParameters()) return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));
        try
        {
            var response = await repository.UpdateReferenceCodeAsync(userId, applicationId, request, cancellationToken);
            return response is null ? Forbid() : Ok(response);
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException) { return Unavailable(); }
    }

    [HttpPost("referencias/inventario/revisar", Name = "revisarMovimientosInventarioReferencia")]
    [Authorize(Roles = "HINADMIN")]
    [ProducesResponseType(typeof(CatalogInventoryReviewResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CatalogInventoryReviewResponse>> ReviewInventory(
        [FromBody] CatalogInventoryReviewRequest request, CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId)) return Unauthorized();
        if (!HasOnlyQueryParameters()) return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));
        try
        {
            var response = await repository.ReviewInventoryAsync(userId, applicationId, request, cancellationToken);
            return response is null ? Forbid() : Ok(response);
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException) { return Unavailable(); }
    }

    [HttpPost("existencias/ajustar", Name = "ajustarExistenciaProducto")]
    [Consumes("application/json", "multipart/form-data")]
    [ProducesResponseType(typeof(CatalogStockBalanceUpdateResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> SetStockBalance(CancellationToken cancellationToken)
    {
        using var requestTiming = InventoryTiming.Measure(logger, "request.total");
        if (!TryReadIdentity(out var userId, out var applicationId)) return Unauthorized();
        if (Request.Query.Count != 0)
            return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));

        if (Request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) == true)
        {
            CatalogStockBalanceUpdateRequest? request;
            try
            {
                using var bindingTiming = InventoryTiming.Measure(logger, "request.bind-json");
                request = await Request.ReadFromJsonAsync<CatalogStockBalanceUpdateRequest>(cancellationToken);
            }
            catch (JsonException) { return BadRequest(new CatalogApiError("INVALID_REQUEST", "Los datos de la solicitud no son válidos.")); }
            if (request is null || !TryValidateModel(request))
                return BadRequest(new CatalogApiError("INVALID_REQUEST", "Los datos de la solicitud no son válidos."));
            try
            {
                var response = await repository.SetStockBalanceAsync(userId, applicationId, request, cancellationToken);
                return response is null ? Forbid() : Ok(response);
            }
            catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
            catch (HinebaCatalogUnavailableException) { return Unavailable(); }
        }

        if (!Request.HasFormContentType)
            return BadRequest(new CatalogApiError("INVALID_REQUEST", "El tipo de contenido no es válido."));

        try
        {
            IFormCollection form;
            using (InventoryTiming.Measure(logger, "request.bind-form"))
                form = await Request.ReadFormAsync(cancellationToken);
            var request = ParseInventoryMobileForm(form);
            if (request is null || !TryValidateModel(request))
                return BadRequest(new CatalogApiError("INVALID_REQUEST", "Los datos de la solicitud no son válidos."));
            var mobileService = HttpContext.RequestServices.GetService<IHinebaInventoryMobileService>();
            if (mobileService is null) return Unavailable();
            var result = await mobileService.ExecuteAsync(userId, applicationId, request, cancellationToken);
            if (result.NoPhoto) return NoContent();
            if (result.PhotoBytes is not null) return File(result.PhotoBytes, "image/jpeg");
            if (result.Response.Outcome is "CONFLICT" or "CONFLICT_PENDING_CLEANUP" or "BUSY")
                return Conflict(result.Response);
            if (result.Response.Outcome is "FAILED_PENDING_CLEANUP")
                return StatusCode(StatusCodes.Status503ServiceUnavailable,
                    new CatalogApiError("PENDING", "La operación requiere conciliación antes de reintentar."));
            return Ok(result.Response);
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException) { return Unavailable(); }
        catch (InvalidDataException) { return BadRequest(new CatalogApiError("INVALID_REQUEST", "Los datos de la solicitud no son válidos.")); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            var traceId = HttpContext.TraceIdentifier;
            logger.LogError("HINEBA mobile inventory failed. TraceId={TraceId}; ErrorType={ErrorType}.",
                traceId, exception.GetType().Name);
            return StatusCode(StatusCodes.Status500InternalServerError,
                new CatalogApiError("INVENTORY_OPERATION_FAILED", $"No se pudo completar la operación. Referencia: {traceId}."));
        }
    }

    private static CatalogInventoryMobileRequest? ParseInventoryMobileForm(IFormCollection form)
    {
        var action = SingleValue(form, "action");
        if (action is null) return null;
        var allowed = action switch
        {
            "save" => new[] { "action", "operationId", "productId", "expectedOnHandQuantity", "targetOnHandQuantity" },
            "status" => new[] { "action", "operationId" },
            "photo" => new[] { "action", "productId" },
            _ => Array.Empty<string>()
        };
        if (allowed.Length == 0 || form.Keys.Any(key => !allowed.Contains(key, StringComparer.Ordinal))
            || form.Keys.Any(key => form[key].Count != 1)) return null;

        if (form.Files.Any(file => !string.Equals(file.Name, "photo", StringComparison.Ordinal))
            || form.Files.Count > 1 || (action != "save" && form.Files.Count != 0)) return null;

        Guid? operationId = null;
        if (form.ContainsKey("operationId"))
        {
            var value = SingleValue(form, "operationId");
            if (value is null || !Guid.TryParseExact(value, "D", out var parsed)) return null;
            operationId = parsed;
        }

        int? productId = null;
        if (form.ContainsKey("productId"))
        {
            var value = SingleValue(form, "productId");
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)) return null;
            productId = parsed;
        }

        decimal? expected = null;
        if (form.ContainsKey("expectedOnHandQuantity"))
        {
            var value = SingleValue(form, "expectedOnHandQuantity");
            if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed)) return null;
            expected = parsed;
        }
        decimal? target = null;
        if (form.ContainsKey("targetOnHandQuantity"))
        {
            var value = SingleValue(form, "targetOnHandQuantity");
            if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed)) return null;
            target = parsed;
        }

        return new CatalogInventoryMobileRequest
        {
            Action = action,
            OperationId = operationId,
            ProductId = productId,
            ExpectedOnHandQuantity = expected,
            TargetOnHandQuantity = target,
            Photo = form.Files.SingleOrDefault()
        };
    }

    private static string? SingleValue(IFormCollection form, string key) =>
        form.TryGetValue(key, out var values) && values.Count == 1 ? values[0] : null;

    [HttpPost("marcas", Name = "listarMarcasCatalogo")]
    [ProducesResponseType(typeof(IReadOnlyList<CatalogBrand>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<IReadOnlyList<CatalogBrand>>> GetBrands(
        [FromBody] CatalogBrandListRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId)) return Unauthorized();
        if (!HasOnlyQueryParameters()) return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));
        try
        {
            var response = await repository.GetBrandsAsync(userId, applicationId, request.Buscar, cancellationToken);
            return response is null ? Forbid() : Ok(response);
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException) { return Unavailable(); }
    }

    [HttpPost("productos/familias-listas", Name = "listarFamiliasYListasCatalogo")]
    [ProducesResponseType(typeof(CatalogFamilyPriceListsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CatalogFamilyPriceListsResponse>> GetFamiliesAndPriceLists(
        [FromBody] CatalogFamilyPriceListsRequest request, CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId)) return Unauthorized();
        if (!HasOnlyQueryParameters()) return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));
        try
        {
            var response = await repository.GetFamiliesAndPriceListsAsync(userId, applicationId, request.FamilyId, cancellationToken);
            return response is null ? Forbid() : Ok(response);
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException) { return Unavailable(); }
    }

    [HttpPost("productos", Name = "crearProductoCatalogo")]
    [ProducesResponseType(typeof(CatalogCreateProductResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CatalogCreateProductResponse>> CreateProduct(
        [FromBody] CatalogCreateProductRequest request, CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId)) return Unauthorized();
        if (!HasOnlyQueryParameters()) return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));
        try
        {
            var response = await repository.CreateProductAsync(userId, applicationId, request, cancellationToken);
            return response is null ? Forbid() : StatusCode(StatusCodes.Status201Created, response);
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException) { return Unavailable(); }
    }

    [HttpPost("productos/detalle", Name = "crearDetalleProductoCatalogo")]
    [ProducesResponseType(typeof(CatalogCreateProductResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CatalogCreateProductResponse>> CreateProductDetail(
        [FromBody] CatalogCreateProductDetailRequest request, CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId)) return Unauthorized();
        if (!HasOnlyQueryParameters()) return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));
        try
        {
            var response = await repository.CreateProductDetailAsync(userId, applicationId, request, cancellationToken);
            return response is null ? Forbid() : StatusCode(StatusCodes.Status201Created, response);
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException) { return Unavailable(); }
    }

    [HttpPut("productos/costo", Name = "actualizarCostoProducto")]
    [ProducesResponseType(typeof(CatalogCostUpdateResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CatalogCostUpdateResponse>> UpdateCost(
        [FromBody] CatalogCostUpdateRequest request, CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId)) return Unauthorized();
        if (!HasOnlyQueryParameters()) return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));
        if (request.ProductId is null or <= 0) return BadRequest(new CatalogApiError("INVALID_ID", "El identificador del producto no es válido."));
        try
        {
            var response = await repository.UpdateCostAsync(userId, applicationId, request.ProductId.Value, request, cancellationToken);
            return response is null ? Forbid() : Ok(response);
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException) { return Unavailable(); }
    }

    [HttpPut("productos/marca", Name = "actualizarMarcaProducto")]
    [ProducesResponseType(typeof(CatalogBrandUpdateResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CatalogBrandUpdateResponse>> UpdateBrand(
        [FromBody] CatalogBrandUpdateRequest request, CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId)) return Unauthorized();
        if (!HasOnlyQueryParameters()) return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));
        if (request.ProductId is null or <= 0) return BadRequest(new CatalogApiError("INVALID_ID", "El identificador del producto no es válido."));
        try
        {
            var response = await repository.UpdateBrandAsync(userId, applicationId, request.ProductId.Value, request, cancellationToken);
            return response is null ? Forbid() : Ok(response);
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException) { return Unavailable(); }
    }

    [HttpDelete("productos", Name = "desactivarProductoCatalogo")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> DeactivateProduct(
        [FromBody] CatalogProductDeactivationRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId)) return Unauthorized();
        if (!HasOnlyQueryParameters())
            return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));
        if (request.ProductId is null or <= 0)
            return BadRequest(new CatalogApiError("INVALID_ID", "El identificador del producto no es válido."));

        try
        {
            var deactivated = await repository.DeactivateProductAsync(
                userId, applicationId, request.ProductId.Value, cancellationToken);
            return deactivated is null ? Forbid() : NoContent();
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException) { return Unavailable(); }
    }

    private ObjectResult OperationError(HinebaCatalogOperationException exception) =>
        StatusCode(exception.StatusCode, new CatalogApiError(exception.Code, exception.Message));

    private bool HasOnlyQueryParameters(params string[] allowed) =>
        Request.Query.Keys.All(key => allowed.Contains(key, StringComparer.OrdinalIgnoreCase));

    private ObjectResult Unavailable() => StatusCode(StatusCodes.Status503ServiceUnavailable,
        new CatalogApiError("UNAVAILABLE", "El catálogo no está disponible temporalmente."));

    private bool TryReadIdentity(out Guid userId, out Guid applicationId)
    {
        userId = Guid.Empty;
        applicationId = Guid.Empty;
        var userIdRaw = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var applicationIdRaw = User.FindFirst("applicationId")?.Value;
        return Guid.TryParse(userIdRaw, out userId) && userId != Guid.Empty
            && Guid.TryParse(applicationIdRaw, out applicationId) && applicationId != Guid.Empty;
    }
    [HttpPost("marcas/administracion/consultar", Name = "consultarMarcasAdministracion")]
    [Authorize(Roles = "HINADMIN")]
    [ProducesResponseType(typeof(CatalogAdminPage), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CatalogAdminPage>> GetAdminBrands(
        [FromBody] CatalogAdminListRequest request, CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId)) return Unauthorized();
        if (!HasOnlyQueryParameters()) return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));
        try
        {
            var response = await repository.GetAdminBrandsAsync(userId, applicationId, request, cancellationToken);
            return response is null ? Forbid() : Ok(response);
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException) { return Unavailable(); }
    }

    [HttpPost("familias/administracion/consultar", Name = "consultarFamiliasAdministracion")]
    [Authorize(Roles = "HINADMIN")]
    [ProducesResponseType(typeof(CatalogAdminPage), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CatalogAdminPage>> GetAdminFamilies(
        [FromBody] CatalogAdminListRequest request, CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId)) return Unauthorized();
        if (!HasOnlyQueryParameters()) return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));
        try
        {
            var response = await repository.GetAdminFamiliesAsync(userId, applicationId, request, cancellationToken);
            return response is null ? Forbid() : Ok(response);
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException) { return Unavailable(); }
    }

    [HttpPost("marcas/administracion/guardar", Name = "guardarMarcaAdministracion")]
    [ProducesResponseType(typeof(CatalogAdminEntry), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CatalogAdminEntry>> SaveAdminBrand(
        [FromBody] CatalogAdminSaveRequest request, CancellationToken cancellationToken) =>
        await SaveAdminMaster("Marca", request, cancellationToken);

    [HttpPost("familias/administracion/guardar", Name = "guardarFamiliaAdministracion")]
    [ProducesResponseType(typeof(CatalogAdminEntry), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CatalogAdminEntry>> SaveAdminFamily(
        [FromBody] CatalogAdminSaveRequest request, CancellationToken cancellationToken) =>
        await SaveAdminMaster("Familia", request, cancellationToken);

    private async Task<ActionResult<CatalogAdminEntry>> SaveAdminMaster(
        string entity, CatalogAdminSaveRequest request, CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId)) return Unauthorized();
        if (!HasOnlyQueryParameters()) return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));
        var nameLimit = entity == "Familia" ? 150 : 200;
        if (request.Nombre is not null && request.Nombre.Trim().Length > nameLimit)
            return BadRequest(new CatalogApiError("INVALID_REQUEST", $"El nombre no debe exceder {nameLimit} caracteres."));
        try
        {
            var response = await repository.SaveAdminMasterAsync(userId, applicationId, entity, request, cancellationToken);
            return response is null ? Forbid() : Ok(response);
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException) { return Unavailable(); }
    }

    [HttpPost("marcas/administracion/baja", Name = "darBajaMarcaAdministracion")]
    [ProducesResponseType(typeof(CatalogAdminEntry), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CatalogAdminEntry>> DeactivateAdminBrand(
        [FromBody] CatalogAdminDeactivateRequest request, CancellationToken cancellationToken) =>
        await DeactivateAdminMaster("Marca", request, cancellationToken);

    [HttpPost("familias/administracion/baja", Name = "darBajaFamiliaAdministracion")]
    [ProducesResponseType(typeof(CatalogAdminEntry), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(CatalogApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CatalogAdminEntry>> DeactivateAdminFamily(
        [FromBody] CatalogAdminDeactivateRequest request, CancellationToken cancellationToken) =>
        await DeactivateAdminMaster("Familia", request, cancellationToken);

    private async Task<ActionResult<CatalogAdminEntry>> DeactivateAdminMaster(
        string entity, CatalogAdminDeactivateRequest request, CancellationToken cancellationToken)
    {
        if (!TryReadIdentity(out var userId, out var applicationId)) return Unauthorized();
        if (!HasOnlyQueryParameters()) return BadRequest(new CatalogApiError("INVALID_REQUEST", "La solicitud contiene parámetros no admitidos."));
        try
        {
            var response = await repository.DeactivateAdminMasterAsync(userId, applicationId, entity, request, cancellationToken);
            return response is null ? Forbid() : Ok(response);
        }
        catch (HinebaCatalogOperationException exception) { return OperationError(exception); }
        catch (HinebaCatalogUnavailableException) { return Unavailable(); }
    }
}
