using System.Globalization;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.RuttoCatalog;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Controllers;

[ApiController]
[ApiExplorerSettings(GroupName = "RAG-RUTTO")]
[Authorize(Policy = CatalogScope.Policy)]
[Route("api/rutto/catalogos")]
public sealed class RuttoCatalogController(RuttoCatalogRepository repository) : ControllerBase
{

    [HttpGet("operadores")]
    public Task<IActionResult> ListOperador(string? search, string? estado, CancellationToken ct) =>
        RunAsync(async scope => Ok(await repository.ListAsync<OperadorItem>(CatalogResource.Operador, scope, search, estado, ct)));

    [HttpPost("operadores")]
    public Task<IActionResult> CreateOperador(OperadorRequest request, CancellationToken ct) =>
        SaveAsync<OperadorItem>(CatalogResource.Operador, null, request, ct);

    [HttpPut("operadores/{id}")]
    public Task<IActionResult> UpdateOperador(long id, OperadorRequest request, CancellationToken ct) =>
        SaveAsync<OperadorItem>(CatalogResource.Operador, id, request, ct);

    [HttpDelete("operadores/{id}")]
    public Task<IActionResult> DeleteOperador(long id, CancellationToken ct) =>
        DeactivateAsync(CatalogResource.Operador, id, ct);

    [HttpGet("unidades")]
    public Task<IActionResult> ListUnidad(string? search, string? estado, CancellationToken ct) =>
        RunAsync(async scope => Ok(await repository.ListAsync<UnidadItem>(CatalogResource.Unidad, scope, search, estado, ct)));

    [HttpPost("unidades")]
    public Task<IActionResult> CreateUnidad(UnidadRequest request, CancellationToken ct) =>
        SaveAsync<UnidadItem>(CatalogResource.Unidad, null, request, ct);

    [HttpPut("unidades/{id}")]
    public Task<IActionResult> UpdateUnidad(long id, UnidadRequest request, CancellationToken ct) =>
        SaveAsync<UnidadItem>(CatalogResource.Unidad, id, request, ct);

    [HttpDelete("unidades/{id}")]
    public Task<IActionResult> DeleteUnidad(long id, CancellationToken ct) =>
        DeactivateAsync(CatalogResource.Unidad, id, ct);

    [HttpGet("ubicaciones")]
    public Task<IActionResult> ListUbicacion(string? search, string? estado, CancellationToken ct) =>
        RunAsync(async scope => Ok(await repository.ListAsync<UbicacionItem>(CatalogResource.Ubicacion, scope, search, estado, ct)));

    [HttpPost("ubicaciones")]
    public Task<IActionResult> CreateUbicacion(UbicacionRequest request, CancellationToken ct) =>
        SaveAsync<UbicacionItem>(CatalogResource.Ubicacion, null, request, ct);

    [HttpPut("ubicaciones/{id}")]
    public Task<IActionResult> UpdateUbicacion(long id, UbicacionRequest request, CancellationToken ct) =>
        SaveAsync<UbicacionItem>(CatalogResource.Ubicacion, id, request, ct);

    [HttpDelete("ubicaciones/{id}")]
    public Task<IActionResult> DeleteUbicacion(long id, CancellationToken ct) =>
        DeactivateAsync(CatalogResource.Ubicacion, id, ct);

    [HttpGet("rutas")]
    public Task<IActionResult> ListRuta(string? search, string? estado, CancellationToken ct) =>
        RunAsync(async scope => Ok(await repository.ListAsync<RutaItem>(CatalogResource.Ruta, scope, search, estado, ct)));

    [HttpPost("rutas")]
    public Task<IActionResult> CreateRuta(RutaRequest request, CancellationToken ct) =>
        SaveAsync<RutaItem>(CatalogResource.Ruta, null, request, ct);

    [HttpPut("rutas/{id}")]
    public Task<IActionResult> UpdateRuta(long id, RutaRequest request, CancellationToken ct) =>
        SaveAsync<RutaItem>(CatalogResource.Ruta, id, request, ct);

    [HttpDelete("rutas/{id}")]
    public Task<IActionResult> DeleteRuta(long id, CancellationToken ct) =>
        DeactivateAsync(CatalogResource.Ruta, id, ct);

    private Task<IActionResult> SaveAsync<T>(CatalogResource resource, long? id, object request, CancellationToken ct) =>
        RunAsync(async scope =>
        {
            if (id is <= 0)
                return InvalidRequest();

            object values = request;
            if (request is RutaRequest ruta)
            {
                if (!TryPositiveId(ruta.OrigenUbicacionId, out var origen) ||
                    !TryPositiveId(ruta.DestinoUbicacionId, out var destino))
                    return InvalidRequest();

                values = new
                {
                    ruta.CodigoRuta,
                    OrigenUbicacionId = origen,
                    DestinoUbicacionId = destino,
                    ruta.DistanciaEstimadaKm,
                    ruta.DuracionEstimadaMinutos,
                    ruta.Activa
                };
            }

            var item = await repository.SaveAsync<T>(resource, scope, id, values, ct);
            return id.HasValue ? Ok(item) : StatusCode(StatusCodes.Status201Created, item);
        });

    private Task<IActionResult> DeactivateAsync(CatalogResource resource, long id, CancellationToken ct) =>
        RunAsync(async scope =>
        {
            if (id <= 0)
                return InvalidRequest();

            await repository.DeactivateAsync(resource, scope, id, ct);
            return NoContent();
        });

    private async Task<IActionResult> RunAsync(Func<CatalogScope, Task<IActionResult>> action)
    {
        var scope = CatalogScope.FromClaims(User);
        if (scope is null)
            return CatalogFailure(403, "FORBIDDEN", "No tiene acceso a este catálogo.");

        try
        {
            return await action(scope);
        }
        catch (SqlException error)
        {
            return error.Number switch
            {
                52001 or 8115 => InvalidRequest(),
                52002 => CatalogFailure(403, "FORBIDDEN", "No tiene acceso a este catálogo."),
                52003 => CatalogFailure(404, "NOT_FOUND", "No se encontró el registro."),
                52004 => CatalogFailure(409, "DUPLICATE_CODE", "El código ya está en uso."),
                52005 => CatalogFailure(409, "IN_USE", "Una ruta activa usa esta ubicación."),
                _ => CatalogFailure(503, "UNAVAILABLE", "El catálogo no está disponible.")
            };
        }
    }

    private static bool TryPositiveId(string? value, out long id) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;

    private IActionResult InvalidRequest() =>
        CatalogFailure(400, "INVALID_REQUEST", "Los datos de la solicitud no son válidos.");

    private ObjectResult CatalogFailure(int status, string code, string message) =>
        StatusCode(status, new CatalogError(code, message));
}
