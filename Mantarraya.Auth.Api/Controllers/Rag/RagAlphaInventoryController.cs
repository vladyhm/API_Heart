using Hineba.AlphaInventory;
using System.Text.RegularExpressions;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Inventory;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Controllers.Rag;

[ApiController]
[Route("api/rag/inventory/alpha")]
[Authorize(Policy = RagAlphaInventoryAccessPolicy.Name)]
[ApiExplorerSettings(GroupName = "RAG-INVENTORY")]
public sealed class RagAlphaInventoryController : ControllerBase
{
    private const string AlphaHost = "hineba.alphaerponline.mx";
    private static readonly Regex HashPattern = new("\\A[0-9A-Fa-f]{64}\\z", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private readonly IRagAlphaInventoryRepository _repository;
    private readonly ILogger<RagAlphaInventoryController> _logger;

    public RagAlphaInventoryController(
        IRagAlphaInventoryRepository repository,
        ILogger<RagAlphaInventoryController> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    [HttpPost("import")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(AlphaInventoryImportResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(AlphaInventoryApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(AlphaInventoryApiError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Import(
        [FromBody] AlphaInventoryImportRequest? request,
        CancellationToken cancellationToken)
    {
        if (Request.QueryString.HasValue)
        {
            return BadRequest(new AlphaInventoryApiError("QUERY_NOT_ALLOWED", "La solicitud no admite parámetros en la URL."));
        }

        var validationError = Validate(request);
        if (validationError is not null)
        {
            return BadRequest(new AlphaInventoryApiError("INVALID_REQUEST", validationError));
        }

        try
        {
            return Ok(await _repository.ImportAsync(request!, cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return StatusCode(499, new AlphaInventoryApiError("REQUEST_CANCELLED", "La solicitud fue cancelada."));
        }
        catch (SqlException ex)
        {
            _logger.LogError("Alpha inventory persistence failed. SQL error number {SqlErrorNumber}.", ex.Number);
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new AlphaInventoryApiError("STAGE_UNAVAILABLE", "No fue posible completar la importación. Intenta de nuevo más tarde."));
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogError("Alpha inventory persistence failed. Error type {ErrorType}.", ex.GetType().Name);
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new AlphaInventoryApiError("STAGE_UNAVAILABLE", "No fue posible completar la importación. Intenta de nuevo más tarde."));
        }
        catch (Exception ex)
        {
            _logger.LogError("Alpha inventory persistence failed. Error type {ErrorType}.", ex.GetType().Name);
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new AlphaInventoryApiError("STAGE_UNAVAILABLE", "No fue posible completar la importación. Intenta de nuevo más tarde."));
        }
    }

    [HttpPost("status")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(AlphaInventoryStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(AlphaInventoryApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(AlphaInventoryApiError), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Status(
        [FromBody] AlphaInventoryStatusRequest? request,
        CancellationToken cancellationToken)
    {
        if (Request.QueryString.HasValue)
        {
            return BadRequest(new AlphaInventoryApiError("QUERY_NOT_ALLOWED", "La solicitud no admite parámetros en la URL."));
        }

        if (request is null || request.IdImportacion <= 0)
        {
            return BadRequest(new AlphaInventoryApiError("INVALID_REQUEST", "idImportacion debe ser mayor que cero."));
        }

        try
        {
            var result = await _repository.GetStatusAsync(request.IdImportacion, cancellationToken);
            return result is null
                ? NotFound(new AlphaInventoryApiError("IMPORT_NOT_FOUND", "No se encontró la importación solicitada."))
                : Ok(result);
        }
        catch (SqlException ex)
        {
            _logger.LogError("Alpha inventory status lookup failed. SQL error number {SqlErrorNumber}.", ex.Number);
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new AlphaInventoryApiError("STAGE_UNAVAILABLE", "No fue posible consultar el estado. Intenta de nuevo más tarde."));
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogError("Alpha inventory status lookup failed. Error type {ErrorType}.", ex.GetType().Name);
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new AlphaInventoryApiError("STAGE_UNAVAILABLE", "No fue posible consultar el estado. Intenta de nuevo más tarde."));
        }
        catch (Exception ex)
        {
            _logger.LogError("Alpha inventory status lookup failed. Error type {ErrorType}.", ex.GetType().Name);
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new AlphaInventoryApiError("STAGE_UNAVAILABLE", "No fue posible consultar el estado. Intenta de nuevo más tarde."));
        }
    }

    private static string? Validate(AlphaInventoryImportRequest? request)
    {
        if (request is null) return "El cuerpo JSON es obligatorio.";
        if (string.IsNullOrWhiteSpace(request.NombreArchivo) || request.NombreArchivo.Length > 260)
            return "nombreArchivo es obligatorio y no debe exceder 260 caracteres.";
        if (!HashPattern.IsMatch(request.HashSha256 ?? string.Empty))
            return "hashSha256 debe contener 64 caracteres hexadecimales.";
        if (!IsAllowedAlphaUrl(request.UrlAcceso) || !IsAllowedAlphaUrl(request.UrlModulo))
            return "Las URLs deben pertenecer al sitio HTTPS autorizado de Alpha.";
        if (string.IsNullOrWhiteSpace(request.PeriodoAlpha) || request.PeriodoAlpha.Length > 80)
            return "periodoAlpha es obligatorio y no debe exceder 80 caracteres.";

        var tipoCarga = request.TipoCarga?.Trim().ToUpperInvariant();
        if (tipoCarga is not ("ALMACEN" or "ALMACEN_BI"))
            return "tipoCarga debe ser ALMACEN o ALMACEN_BI.";

        if (tipoCarga == "ALMACEN_BI")
        {
            if (request.Lineas is null || request.ProductosBi is null
                || request.Lineas.Count != 0 || request.ProductosBi.Count != request.TotalLineas
                || request.TotalLineas <= 0)
                return "totalLineas debe coincidir con productosBi y lineas debe estar vacía en modo ALMACEN_BI.";

            var biKeys = new HashSet<(string Warehouse, string Product)>();
            for (var index = 0; index < request.ProductosBi.Count; index++)
            {
                var product = request.ProductosBi[index];
                var expectedNumber = index + 1;
                if (product is null || product.NumeroLinea != expectedNumber)
                    return $"Línea BI {expectedNumber}: numeroLinea debe continuar la secuencia 1..totalLineas.";
                if (!string.Equals(product.Almacen, "HINEBA", StringComparison.Ordinal)
                    || string.IsNullOrWhiteSpace(product.Codigo) || product.Codigo.Length > 256
                    || !string.Equals(product.Codigo, product.Codigo.Trim(), StringComparison.Ordinal)
                    || string.IsNullOrWhiteSpace(product.Descripcion) || product.Descripcion.Length > 1000
                    || string.IsNullOrWhiteSpace(product.Clase) || product.Clase.Length > 100
                    || !string.Equals(product.Clase, product.Clase.Trim(), StringComparison.Ordinal)
                    || HasControlCharacters(product.Codigo) || HasControlCharacters(product.Descripcion)
                    || HasControlCharacters(product.Clase))
                    return $"Línea BI {expectedNumber}: almacén, código, descripción o clase no cumplen el contrato.";
                if (product.Cantidad < 0 || product.CostoRegularUnitario < 0
                    || DecimalScale(product.Cantidad) > 8 || DecimalScale(product.CostoRegularUnitario) > 8)
                    return $"Línea BI {expectedNumber}: cantidad y costo deben ser no negativos con hasta ocho decimales.";
                if (!biKeys.Add((product.Almacen, product.Codigo)))
                    return $"Línea BI {expectedNumber}: clave de almacén y código repetida en la captura.";
            }
            if (request.ProductosBi.Any(product => product is null))
                return "La lista productosBi contiene un producto vacío.";
            return null;
        }

        if (request.ProductosBi is null || request.ProductosBi.Count != 0
            || request.TotalLineas <= 0 || request.Lineas is null || request.Lineas.Count != request.TotalLineas)
            return "totalLineas debe coincidir con lineas y productosBi debe estar vacía o ausente en modo ALMACEN.";
        if (request.Lineas.Any(line => line is null)) return "La lista contiene una línea vacía.";
        var keys = new HashSet<(string Warehouse, string Product)>();
        for (var index = 0; index < request.Lineas.Count; index++)
        {
            var line = request.Lineas[index];
            var expectedNumber = index + 1;
            if (line.NumeroLinea != expectedNumber)
                return $"Línea {expectedNumber}: numeroLinea debe continuar la secuencia 1..totalLineas.";
            if (!AlphaInventoryLineParser.TryParse(line.LineaOriginal, out var source, out var error))
                return $"Línea {expectedNumber}: {error}";
            if (!string.Equals(source!.Warehouse, line.Almacen, StringComparison.Ordinal)
                || !string.Equals(source.Product, line.ProductoAlphaId, StringComparison.Ordinal)
                || source.Quantity != line.ExistenciaFisica)
                return $"Línea {expectedNumber}: los campos enviados no coinciden con la línea original y su cantidad normalizada.";
            if (!keys.Add((source.Warehouse, source.Product)))
                return $"Línea {expectedNumber}: clave de almacén y producto repetida en el archivo.";
        }

        return null;
    }

    private static int DecimalScale(decimal value) => (decimal.GetBits(value)[3] >> 16) & 0x7F;

    private static bool HasControlCharacters(string value) => value.Any(char.IsControl);

    private static bool IsAllowedAlphaUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && string.Equals(uri.Host, AlphaHost, StringComparison.OrdinalIgnoreCase)
        && uri.IsDefaultPort
        && string.IsNullOrEmpty(uri.UserInfo)
        && uri.AbsolutePath.StartsWith("/web/", StringComparison.OrdinalIgnoreCase);
}
