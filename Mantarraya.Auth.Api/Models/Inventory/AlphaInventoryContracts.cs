using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.Inventory;

public sealed class AlphaInventoryImportRequest
{
    [JsonPropertyName("tipoCarga")]
    public string TipoCarga { get; init; } = "ALMACEN";

    [JsonPropertyName("nombreArchivo")]
    public string NombreArchivo { get; init; } = string.Empty;

    [JsonPropertyName("hashSha256")]
    public string HashSha256 { get; init; } = string.Empty;

    [JsonPropertyName("urlAcceso")]
    public string UrlAcceso { get; init; } = string.Empty;

    [JsonPropertyName("urlModulo")]
    public string UrlModulo { get; init; } = string.Empty;

    [JsonPropertyName("periodoAlpha")]
    public string PeriodoAlpha { get; init; } = string.Empty;

    [JsonPropertyName("totalLineas")]
    public int TotalLineas { get; init; }

    [JsonPropertyName("lineas")]
    public List<AlphaInventoryLineRequest> Lineas { get; init; } = [];

    [JsonPropertyName("productosBi")]
    public List<AlphaInventoryBiProductRequest> ProductosBi { get; init; } = [];
}

public sealed class AlphaInventoryBiProductRequest
{
    [JsonPropertyName("numeroLinea")]
    public int NumeroLinea { get; init; }

    [JsonPropertyName("almacen")]
    public string Almacen { get; init; } = string.Empty;

    [JsonPropertyName("codigo")]
    public string Codigo { get; init; } = string.Empty;

    [JsonPropertyName("descripcion")]
    public string Descripcion { get; init; } = string.Empty;

    [JsonPropertyName("clase")]
    public string Clase { get; init; } = string.Empty;

    [JsonPropertyName("cantidad")]
    public decimal Cantidad { get; init; }

    [JsonPropertyName("costoRegularUnitario")]
    public decimal CostoRegularUnitario { get; init; }
}

public sealed class AlphaInventoryLineRequest
{
    [JsonPropertyName("numeroLinea")]
    public int NumeroLinea { get; init; }

    [JsonPropertyName("almacen")]
    public string Almacen { get; init; } = string.Empty;

    [JsonPropertyName("productoAlphaId")]
    public string ProductoAlphaId { get; init; } = string.Empty;

    [JsonPropertyName("existenciaFisica")]
    public decimal ExistenciaFisica { get; init; }

    [JsonPropertyName("lineaOriginal")]
    public string LineaOriginal { get; init; } = string.Empty;
}

public sealed record AlphaInventoryImportResponse(
    [property: JsonPropertyName("idImportacion")] long IdImportacion,
    [property: JsonPropertyName("estado")] string Estado,
    [property: JsonPropertyName("totalLineasDetectadas")] int TotalLineasDetectadas,
    [property: JsonPropertyName("totalRecibidas")] int TotalRecibidas,
    [property: JsonPropertyName("totalRechazadas")] int TotalRechazadas,
    [property: JsonPropertyName("esDuplicada")] bool EsDuplicada,
    [property: JsonPropertyName("fechaInicio")] DateTime FechaInicio,
    [property: JsonPropertyName("fechaFin")] DateTime? FechaFin,
    [property: JsonPropertyName("diagnostico")] string? Diagnostico,
    [property: JsonPropertyName("tipoCarga")] string TipoCarga = "ALMACEN");

public sealed record AlphaInventoryStatusRequest(
    [property: JsonPropertyName("idImportacion")] long IdImportacion);

public sealed record AlphaInventoryStatusResponse(
    [property: JsonPropertyName("idImportacion")] long IdImportacion,
    [property: JsonPropertyName("nombreArchivo")] string NombreArchivo,
    [property: JsonPropertyName("hashSha256")] string HashSha256,
    [property: JsonPropertyName("urlAcceso")] string UrlAcceso,
    [property: JsonPropertyName("urlModulo")] string UrlModulo,
    [property: JsonPropertyName("periodoAlpha")] string PeriodoAlpha,
    [property: JsonPropertyName("fechaInicio")] DateTime FechaInicio,
    [property: JsonPropertyName("fechaFin")] DateTime? FechaFin,
    [property: JsonPropertyName("estado")] string Estado,
    [property: JsonPropertyName("totalLineasDetectadas")] int TotalLineasDetectadas,
    [property: JsonPropertyName("totalRecibidas")] int TotalRecibidas,
    [property: JsonPropertyName("totalRechazadas")] int TotalRechazadas,
    [property: JsonPropertyName("diagnostico")] string? Diagnostico,
    [property: JsonPropertyName("tipoCarga")] string TipoCarga = "ALMACEN");

public sealed record AlphaInventoryApiError(
    [property: JsonPropertyName("codigo")] string Codigo,
    [property: JsonPropertyName("mensaje")] string Mensaje);
