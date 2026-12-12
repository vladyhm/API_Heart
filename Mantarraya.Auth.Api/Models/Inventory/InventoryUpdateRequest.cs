using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.Inventory;

public sealed class InventoryUpdateRequest
{
    [JsonPropertyName("sourceFile")]
    public string SourceFile { get; set; } = string.Empty;

    [JsonPropertyName("sheet")]
    public string Sheet { get; set; } = string.Empty;

    [JsonPropertyName("totalRecords")]
    public int TotalRecords { get; set; }

    [JsonPropertyName("items")]
    public List<InventoryUpdateItem> Items { get; set; } = new();
}

public sealed class InventoryUpdateItem
{
    [JsonPropertyName("CLAVE")]
    public int? Clave { get; set; }

    [JsonPropertyName("TIPDESCR")]
    public string? TipoDescripcion { get; set; }

    [JsonPropertyName("CLAVE2")]
    public string Clave2 { get; set; } = string.Empty;

    [JsonPropertyName("PRODUCTO")]
    public string? Producto { get; set; }

    [JsonPropertyName("FUCOMPRA")]
    public DateOnly? FechaUltimaCompra { get; set; }

    [JsonPropertyName("INVINICIAL")]
    public decimal? InventarioInicial { get; set; }

    [JsonPropertyName("UMEDIDA")]
    public string? UnidadMedida { get; set; }

    [JsonPropertyName("EXISTENCIA")]
    public int? Existencia { get; set; }

    [JsonPropertyName("COSTO")]
    public decimal? Costo { get; set; }

    [JsonPropertyName("PRECIOP")]
    public decimal? PrecioPublico { get; set; }

    [JsonPropertyName("INVERSION")]
    public decimal? Inversion { get; set; }
}

public sealed class PriceQuantityUpdateRequest
{
    [JsonPropertyName("items")]
    public List<PriceQuantityUpdateItem> Items { get; set; } = new();
}

public sealed class PriceQuantityUpdateItem
{
    [JsonPropertyName("CLAVE2")]
    public string Clave2 { get; set; } = string.Empty;

    [JsonPropertyName("PRODUCTO")]
    public string Producto { get; set; } = string.Empty;

    [JsonPropertyName("EXISTENCIA")]
    public int? Existencia { get; set; }

    [JsonPropertyName("COSTO")]
    public decimal? Costo { get; set; }
}
