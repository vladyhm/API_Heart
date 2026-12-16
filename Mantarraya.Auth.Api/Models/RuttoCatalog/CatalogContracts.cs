using System.Security.Claims;
using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.RuttoCatalog;

public sealed record CatalogError(string Code, string Message);
public sealed record CatalogList<T>(IReadOnlyList<T> Items, int Total);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OperadorRequest(string? CodigoOperador, string? NombreCompleto, string? Telefono, bool? Activo);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UnidadRequest(string? CodigoUnidad, string? Placas, string? Marca, string? Modelo, bool? Activa);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UbicacionRequest(string? Nombre, string? Tipo, decimal? Latitud, decimal? Longitud, bool? Activa);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RutaRequest(
    string? CodigoRuta,
    string? OrigenUbicacionId,
    string? DestinoUbicacionId,
    decimal? DistanciaEstimadaKm,
    int? DuracionEstimadaMinutos,
    bool? Activa);

public sealed record OperadorItem(string Id, string Codigo, string NombreCompleto, string? Telefono, bool Activo);
public sealed record UnidadItem(string Id, string Codigo, string Placas, string? Marca, string? Modelo, bool Activa);
public sealed record UbicacionItem(string Id, string Clave, string Nombre, string Tipo, decimal Latitud, decimal Longitud, bool Activa);
public sealed record RutaItem(
    string Id,
    string Codigo,
    string OrigenUbicacionId,
    string OrigenNombre,
    string DestinoUbicacionId,
    string DestinoNombre,
    decimal? DistanciaEstimadaKm,
    int? DuracionEstimadaMinutos,
    bool Activa);

internal sealed record CatalogScope(Guid CompanyId, Guid UserId, Guid ApplicationId)
{
    internal const string Policy = "RuttoCatalogAdministrator";

    internal static CatalogScope? FromClaims(ClaimsPrincipal user)
    {
        if (!string.Equals(user.FindFirstValue("applicationCode"), "RUTTO", StringComparison.OrdinalIgnoreCase) ||
            !user.FindAll(ClaimTypes.Role).Any(role => string.Equals(role.Value, "Administrador", StringComparison.OrdinalIgnoreCase)) ||
            !Guid.TryParse(user.FindFirstValue("companyId"), out var companyId) || companyId == Guid.Empty ||
            !Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub"), out var userId) || userId == Guid.Empty ||
            !Guid.TryParse(user.FindFirstValue("applicationId"), out var applicationId) || applicationId == Guid.Empty)
            return null;

        return new CatalogScope(companyId, userId, applicationId);
    }
}

internal enum CatalogResource { Operador, Unidad, Ubicacion, Ruta }
