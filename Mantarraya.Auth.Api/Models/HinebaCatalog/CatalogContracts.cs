using System.Data;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.HinebaCatalog;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogSearchRequest : IValidatableObject
{
    [JsonPropertyName("modoConsulta")]
    [Required]
    [RegularExpression("^(inicial|texto|filtros)$")]
    public string? ModoConsulta { get; init; }

    [JsonPropertyName("texto")]
    [Required(AllowEmptyStrings = true)]
    [StringLength(500)]
    public string? Texto { get; init; }

    [JsonPropertyName("familyId")]
    [Range(1, int.MaxValue)]
    public int? FamilyId { get; init; }

    [JsonPropertyName("brandId")]
    [Range(1, int.MaxValue)]
    public int? BrandId { get; init; }

    [JsonPropertyName("soloVariasOpciones")]
    [Required]
    public bool? SoloVariasOpciones { get; init; }

    [JsonPropertyName("soloConCosto")]
    [Required]
    public bool? SoloConCosto { get; init; }

    [JsonPropertyName("activo")]
    [Required]
    public bool? Activo { get; init; }

    [JsonPropertyName("soloInventarioPendiente")]
    public bool SoloInventarioPendiente { get; init; }

    [JsonPropertyName("pagina")]
    [Required]
    [Range(1, int.MaxValue)]
    public int? Pagina { get; init; }

    [JsonPropertyName("tamanoPagina")]
    [Required]
    [Range(1, 100)]
    public int? TamanoPagina { get; init; }

    [JsonPropertyName("registrarBusqueda")]
    [Required]
    public bool? RegistrarBusqueda { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Texto is null)
        {
            yield return new ValidationResult("El campo texto es obligatorio.", [nameof(Texto)]);
        }

        if (ModoConsulta == "texto" && string.IsNullOrEmpty(Texto?.Trim(' ')))
        {
            yield return new ValidationResult(
                "El modo texto requiere un término.",
                [nameof(Texto)]);
        }

        if (RegistrarBusqueda == true && ModoConsulta != "texto")
        {
            yield return new ValidationResult(
                "Sólo una búsqueda explícita en modo texto puede registrarse.",
                [nameof(RegistrarBusqueda), nameof(ModoConsulta)]);
        }
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogExportRequest : IValidatableObject
{
    [JsonPropertyName("modoConsulta")]
    [Required]
    [RegularExpression("^(inicial|texto|filtros)$")]
    public string? ModoConsulta { get; init; }

    [JsonPropertyName("texto")]
    [Required(AllowEmptyStrings = true)]
    [StringLength(500)]
    public string? Texto { get; init; }

    [JsonPropertyName("familyId")]
    [Range(1, int.MaxValue)]
    public int? FamilyId { get; init; }

    [JsonPropertyName("brandId")]
    [Range(1, int.MaxValue)]
    public int? BrandId { get; init; }

    [JsonPropertyName("soloVariasOpciones")]
    [Required]
    public bool? SoloVariasOpciones { get; init; }

    [JsonPropertyName("soloConCosto")]
    [Required]
    public bool? SoloConCosto { get; init; }

    [JsonPropertyName("activo")]
    [Required]
    public bool? Activo { get; init; }

    [JsonPropertyName("soloInventarioPendiente")]
    public bool SoloInventarioPendiente { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Texto is null)
            yield return new ValidationResult("El campo texto es obligatorio.", [nameof(Texto)]);
        if (ModoConsulta == "texto" && string.IsNullOrEmpty(Texto?.Trim(' ')))
            yield return new ValidationResult("El modo texto requiere un término.", [nameof(Texto)]);
    }
}

public sealed record CatalogNamedId(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("nombre")] string Nombre);

public sealed record CatalogSummary(
    [property: JsonPropertyName("productos")] int Productos,
    [property: JsonPropertyName("familias")] int Familias,
    [property: JsonPropertyName("marcas")] int Marcas);

public sealed record CatalogAvailableFilters(
    [property: JsonPropertyName("familias")] IReadOnlyList<CatalogNamedId> Familias,
    [property: JsonPropertyName("marcas")] IReadOnlyList<CatalogNamedId> Marcas);

public sealed record CatalogAppliedCriteria(
    [property: JsonPropertyName("modoConsulta")] string ModoConsulta,
    [property: JsonPropertyName("texto")] string Texto,
    [property: JsonPropertyName("familyId")] int? FamilyId,
    [property: JsonPropertyName("brandId")] int? BrandId,
    [property: JsonPropertyName("soloVariasOpciones")] bool SoloVariasOpciones,
    [property: JsonPropertyName("soloConCosto")] bool SoloConCosto,
    [property: JsonPropertyName("activo")] bool Activo,
    [property: JsonPropertyName("pagina")] int Pagina,
    [property: JsonPropertyName("tamanoPagina")] int TamanoPagina,
    [property: JsonPropertyName("soloInventarioPendiente")] bool SoloInventarioPendiente = false);

public sealed record CatalogProductGroup(
    [property: JsonPropertyName("codigo")] string Codigo,
    [property: JsonPropertyName("descripcion")] string Descripcion,
    [property: JsonPropertyName("familias")] IReadOnlyList<CatalogNamedId> Familias,
    [property: JsonPropertyName("marcas")] IReadOnlyList<CatalogNamedId> Marcas,
    [property: JsonPropertyName("totalOpciones")] int TotalOpciones,
    [property: JsonPropertyName("totalMarcas")] int TotalMarcas,
    [property: JsonPropertyName("generalQuantity")] decimal? GeneralQuantity,
    [property: JsonPropertyName("movimientosPendientes")] IReadOnlyList<string>? MovimientosPendientes = null,
    [property: JsonPropertyName("usuariosOrigen")] IReadOnlyList<string>? UsuariosOrigen = null);

public sealed record CatalogPagination(
    [property: JsonPropertyName("pagina")] int Pagina,
    [property: JsonPropertyName("tamanoPagina")] int TamanoPagina,
    [property: JsonPropertyName("totalGrupos")] int TotalGrupos,
    [property: JsonPropertyName("totalPaginas")] int TotalPaginas);

public sealed record CatalogSearchResponse(
    [property: JsonPropertyName("resumen")] CatalogSummary Resumen,
    [property: JsonPropertyName("filtros")] CatalogAvailableFilters Filtros,
    [property: JsonPropertyName("criteriosAplicados")] CatalogAppliedCriteria CriteriosAplicados,
    [property: JsonPropertyName("resultados")] IReadOnlyList<CatalogProductGroup> Resultados,
    [property: JsonPropertyName("paginacion")] CatalogPagination Paginacion);

public sealed record CatalogExportRow(
    [property: JsonPropertyName("cveProd")] string CveProd,
    [property: JsonPropertyName("cantProd")] decimal? CantProd,
    [property: JsonPropertyName("cantDetalle")] decimal CantDetalle,
    [property: JsonPropertyName("costoEntr")] decimal? CostoEntr,
    [property: JsonPropertyName("cseProd")] string? CseProd,
    [property: JsonPropertyName("descProd")] string DescProd,
    [property: JsonPropertyName("cveTial")] string? CveTial);

public sealed record CatalogExportResponse(
    [property: JsonPropertyName("totalReferencias")] int TotalReferencias,
    [property: JsonPropertyName("filas")] IReadOnlyList<CatalogExportRow> Filas);

public sealed record CatalogRecentSearch(
    [property: JsonPropertyName("texto")] string Texto,
    [property: JsonPropertyName("ultimaBusquedaUtc")] DateTimeOffset UltimaBusquedaUtc);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogProductDeactivationRequest
{
    [JsonPropertyName("productId")]
    [Required]
    [Range(1, int.MaxValue)]
    public int? ProductId { get; init; }
}

public sealed record CatalogApiError(
    [property: JsonPropertyName("codigo")] string Codigo,
    [property: JsonPropertyName("mensaje")] string Mensaje);

public sealed record CatalogSummaryRow(int Productos, int Familias, int Marcas);

public sealed record CatalogPaginationRow(string ModoConsulta, int Pagina, int TamanoPagina, int TotalGrupos, int TotalPaginas);

public sealed record CatalogGroupRow(string Codigo, string Descripcion, int TotalOpciones, int TotalMarcas, decimal? GeneralQuantity);
public sealed record CatalogPendingMovementRow(string Codigo, string Descripcion, string MovementId, string? ActorName);

public sealed record CatalogFacetRow(string Codigo, string Descripcion, int Id, string Nombre);

public sealed record CatalogRecentSearchRow(string Texto, DateTime UltimaBusquedaUtc);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogReferenceDetailRequest : IValidatableObject
{
    [JsonPropertyName("codigo"), Required, StringLength(100)]
    public string? Codigo { get; init; }

    [JsonPropertyName("descripcion"), Required, StringLength(500)]
    public string? Descripcion { get; init; }

    [JsonPropertyName("alcance"), Required, RegularExpression("^(resultado|referencia)$")]
    public string? Alcance { get; init; }

    [JsonPropertyName("criterios")]
    public CatalogReferenceCriteria? Criterios { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Alcance == "resultado" && Criterios is null)
            yield return new ValidationResult("El alcance resultado requiere criterios.", [nameof(Criterios)]);
        if (Alcance == "referencia" && Criterios is not null)
            yield return new ValidationResult("El alcance referencia no acepta criterios.", [nameof(Criterios)]);
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogReferenceCriteria
{
    [JsonPropertyName("modoConsulta"), Required, RegularExpression("^(inicial|texto|filtros)$")]
    public string? ModoConsulta { get; init; }

    [JsonPropertyName("texto"), StringLength(500)]
    public string? Texto { get; init; }

    [JsonPropertyName("familyId"), Range(1, int.MaxValue)]
    public int? FamilyId { get; init; }

    [JsonPropertyName("brandId"), Range(1, int.MaxValue)]
    public int? BrandId { get; init; }

    [JsonPropertyName("soloVariasOpciones"), Required]
    public bool? SoloVariasOpciones { get; init; }

    [JsonPropertyName("soloConCosto"), Required]
    public bool? SoloConCosto { get; init; }

    [JsonPropertyName("activo"), Required]
    public bool? Activo { get; init; }

    [JsonPropertyName("soloInventarioPendiente")]
    public bool SoloInventarioPendiente { get; init; }
}

public sealed record CatalogReferenceDetailResponse(
    [property: JsonPropertyName("codigo")] string Codigo,
    [property: JsonPropertyName("descripcion")] string Descripcion,
    [property: JsonPropertyName("totalOpciones")] int TotalOpciones,
    [property: JsonPropertyName("totalMarcas")] int TotalMarcas,
    [property: JsonPropertyName("productFamilyId")] int? ProductFamilyId,
    [property: JsonPropertyName("generalQuantity")] decimal? GeneralQuantity,
    [property: JsonPropertyName("opciones")] IReadOnlyList<CatalogReferenceOption> Opciones);

public sealed record CatalogReferenceOption(
    [property: JsonPropertyName("productId")] int ProductId,
    [property: JsonPropertyName("brandId")] int BrandId,
    [property: JsonPropertyName("nombre")] string Nombre,
    [property: JsonPropertyName("descripcion")] string Descripcion,
    [property: JsonPropertyName("familyId")] int FamilyId,
    [property: JsonPropertyName("cost")] decimal? Cost,
    [property: JsonPropertyName("costWithTax")] decimal? CostWithTax,
    [property: JsonPropertyName("onHandQuantity")] decimal OnHandQuantity,
    [property: JsonPropertyName("productoActivo")] bool ProductoActivo,
    [property: JsonPropertyName("editable")] bool Editable,
    [property: JsonPropertyName("precios")] IReadOnlyList<CatalogReferencePrice> Precios);

public sealed record CatalogReferencePrice(
    [property: JsonPropertyName("priceId")] int? PriceId,
    [property: JsonPropertyName("priceListId")] int PriceListId,
    [property: JsonPropertyName("lista")] string Lista,
    [property: JsonPropertyName("factor")] decimal Factor,
    [property: JsonPropertyName("includesVat")] bool IncludesVat,
    [property: JsonPropertyName("price")] decimal? Price,
    [property: JsonPropertyName("validFrom")] DateTimeOffset? ValidFrom,
    [property: JsonPropertyName("validTo")] DateTimeOffset? ValidTo);

public sealed record CatalogReferenceDetailHeaderRow(string Codigo, string Descripcion, int TotalOpciones,
    int TotalMarcas, int? ProductFamilyId, decimal? GeneralQuantity);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogReferenceDescriptionUpdateRequest : IValidatableObject
{
    [JsonPropertyName("codigo"), Required, StringLength(100)]
    public string? Codigo { get; init; }

    [JsonPropertyName("familyId"), Required, Range(1, int.MaxValue)]
    public int? FamilyId { get; init; }

    [JsonPropertyName("descripcion"), Required, StringLength(500)]
    public string? Descripcion { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Codigo))
            yield return new ValidationResult("El código de referencia es obligatorio.", [nameof(Codigo)]);
        else if (Codigo.Trim().Length > 100)
            yield return new ValidationResult("El código de referencia no debe exceder 100 caracteres.", [nameof(Codigo)]);
        if (string.IsNullOrWhiteSpace(Descripcion))
            yield return new ValidationResult("La descripción principal es obligatoria.", [nameof(Descripcion)]);
        else if (Descripcion.Trim().Length > 500)
            yield return new ValidationResult("La descripción no debe exceder 500 caracteres.", [nameof(Descripcion)]);
    }
}

public sealed record CatalogReferenceDescriptionUpdateResponse(
    [property: JsonPropertyName("codigo")] string Codigo,
    [property: JsonPropertyName("familyId")] int FamilyId,
    [property: JsonPropertyName("descripcion")] string Descripcion,
    [property: JsonPropertyName("productosActualizados")] int ProductosActualizados);

public sealed record CatalogReferenceDescriptionUpdateRow(
    string Codigo, int FamilyId, string Descripcion, int ProductosActualizados);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogReferenceCodeUpdateRequest : IValidatableObject
{
    [JsonPropertyName("codigo"), Required, StringLength(100)] public string? Codigo { get; init; }
    [JsonPropertyName("familyId"), Required, Range(1, int.MaxValue)] public int? FamilyId { get; init; }
    [JsonPropertyName("nuevoCodigo"), Required, StringLength(100)] public string? NuevoCodigo { get; init; }
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Codigo) || Codigo.Trim().Length > 100)
            yield return new ValidationResult("El código actual es obligatorio y no debe exceder 100 caracteres.", [nameof(Codigo)]);
        if (string.IsNullOrWhiteSpace(NuevoCodigo) || NuevoCodigo.Trim().Length > 100)
            yield return new ValidationResult("El nuevo código es obligatorio y no debe exceder 100 caracteres.", [nameof(NuevoCodigo)]);
    }
}
public sealed record CatalogReferenceCodeUpdateResponse(
    [property: JsonPropertyName("codigo")] string Codigo,
    [property: JsonPropertyName("familyId")] int FamilyId,
    [property: JsonPropertyName("nuevoCodigo")] string NuevoCodigo,
    [property: JsonPropertyName("productosActualizados")] int ProductosActualizados);
public sealed record CatalogReferenceCodeUpdateRow(string Codigo, int FamilyId, string NuevoCodigo, int ProductosActualizados);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogInventoryReviewRequest : IValidatableObject
{
    [JsonPropertyName("codigo"), Required, StringLength(100)] public string? Codigo { get; init; }
    [JsonPropertyName("movementIds"), Required, MinLength(1), MaxLength(10000)] public IReadOnlyList<string>? MovementIds { get; init; }
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Codigo) || Codigo.Trim().Length > 100)
            yield return new ValidationResult("El código es obligatorio.", [nameof(Codigo)]);
        if (MovementIds is null || MovementIds.Count == 0 || MovementIds.Any(value => !long.TryParse(value, out var id) || id <= 0))
            yield return new ValidationResult("Los movimientos pendientes no son válidos.", [nameof(MovementIds)]);
        else if (MovementIds.Distinct(StringComparer.Ordinal).Count() != MovementIds.Count)
            yield return new ValidationResult("La lista contiene movimientos repetidos.", [nameof(MovementIds)]);
    }
}
public sealed record CatalogInventoryReviewResponse(
    [property: JsonPropertyName("codigo")] string Codigo,
    [property: JsonPropertyName("movimientosRevisados")] int MovimientosRevisados,
    [property: JsonPropertyName("reviewedAt")] DateTime ReviewedAt);
public sealed record CatalogInventoryReviewRow(string Codigo, int MovimientosRevisados, DateTime ReviewedAt);

public sealed record CatalogReferenceDetailPriceRow(
    int ProductId, int BrandId, string Marca, int FamilyId, bool ProductoActivo,
    decimal OnHandQuantity, int? PriceId, int PriceListId, string Lista, decimal Factor, bool IncludesVat,
    decimal? Cost, decimal? CostWithTax, decimal? Price, DateTime? ValidFrom, DateTime? ValidTo);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogStockBalanceUpdateRequest : IValidatableObject
{
    [JsonPropertyName("productId"), Required, Range(1, int.MaxValue)]
    public int? ProductId { get; init; }

    [JsonPropertyName("expectedOnHandQuantity"), Required, Range(typeof(decimal), "0", "99999999999999")]
    public decimal? ExpectedOnHandQuantity { get; init; }

    [JsonPropertyName("targetOnHandQuantity"), Required, Range(typeof(decimal), "0", "99999999999999")]
    public decimal? TargetOnHandQuantity { get; init; }

    [JsonPropertyName("operationId"), Required]
    public Guid? OperationId { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ExpectedOnHandQuantity.HasValue && decimal.Round(ExpectedOnHandQuantity.Value, 4, MidpointRounding.ToZero) != ExpectedOnHandQuantity.Value)
            yield return new ValidationResult("El saldo esperado admite hasta cuatro decimales.", [nameof(ExpectedOnHandQuantity)]);
        if (TargetOnHandQuantity.HasValue && decimal.Round(TargetOnHandQuantity.Value, 4, MidpointRounding.ToZero) != TargetOnHandQuantity.Value)
            yield return new ValidationResult("El saldo objetivo admite hasta cuatro decimales.", [nameof(TargetOnHandQuantity)]);
        if (OperationId == Guid.Empty)
            yield return new ValidationResult("OperationId debe ser un UUID distinto de cero.", [nameof(OperationId)]);
    }
}

public sealed record CatalogStockBalanceUpdateRow(string Outcome, int ProductId, long? MovementId, decimal OnHandQuantity);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogInventoryMobileRequest : IValidatableObject
{
    public string? Action { get; init; }
    public Guid? OperationId { get; init; }
    public int? ProductId { get; init; }
    public decimal? ExpectedOnHandQuantity { get; init; }
    public decimal? TargetOnHandQuantity { get; init; }
    public IFormFile? Photo { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Action is not ("save" or "status" or "photo"))
            yield return new ValidationResult("La acción móvil no es válida.", [nameof(Action)]);
        if (Action == "save")
        {
            if (!OperationId.HasValue || OperationId.Value == Guid.Empty)
                yield return new ValidationResult("OperationId es obligatorio y distinto de cero.", [nameof(OperationId)]);
            if (ProductId is null or <= 0)
                yield return new ValidationResult("ProductId es obligatorio.", [nameof(ProductId)]);
            if (ExpectedOnHandQuantity is null or < 0 || TargetOnHandQuantity is null or < 0)
                yield return new ValidationResult("El saldo esperado y objetivo deben ser no negativos.");
            if (ExpectedOnHandQuantity > 99999999999999.9999m || TargetOnHandQuantity > 99999999999999.9999m)
                yield return new ValidationResult("El saldo excede el rango decimal permitido por inventario.");
            if (ExpectedOnHandQuantity is { } expected && decimal.Round(expected, 4, MidpointRounding.ToZero) != expected)
                yield return new ValidationResult("El saldo esperado admite hasta cuatro decimales.", [nameof(ExpectedOnHandQuantity)]);
            if (TargetOnHandQuantity is { } target && decimal.Round(target, 4, MidpointRounding.ToZero) != target)
                yield return new ValidationResult("El saldo objetivo admite hasta cuatro decimales.", [nameof(TargetOnHandQuantity)]);
            if (Photo is { Length: > 1_048_576 })
                yield return new ValidationResult("La fotografía no puede exceder 1 MiB.", [nameof(Photo)]);
        }
        else if (Action == "status")
        {
            if (!OperationId.HasValue || OperationId.Value == Guid.Empty)
                yield return new ValidationResult("OperationId es obligatorio y distinto de cero.", [nameof(OperationId)]);
            if (ProductId is not null || ExpectedOnHandQuantity is not null || TargetOnHandQuantity is not null || Photo is not null)
                yield return new ValidationResult("status sólo admite OperationId.");
        }
        else if (Action == "photo")
        {
            if (ProductId is null or <= 0)
                yield return new ValidationResult("ProductId es obligatorio.", [nameof(ProductId)]);
            if (OperationId is not null || ExpectedOnHandQuantity is not null || TargetOnHandQuantity is not null || Photo is not null)
                yield return new ValidationResult("photo sólo admite ProductId.");
        }
    }
}

public sealed class CatalogInventoryMobileSqlRequest
{
    public required string MobileAction { get; init; }
    public Guid? OperationId { get; init; }
    public int? ProductId { get; init; }
    public decimal? ExpectedOnHandQuantity { get; init; }
    public decimal? TargetOnHandQuantity { get; init; }
    public bool? HasPhoto { get; init; }
    public byte[]? PhotoSha256 { get; init; }
    public string? SmallImagePath { get; init; }
    public string? LargeImagePath { get; init; }
    public Guid? LeaseToken { get; init; }
    public long? LeaseGeneration { get; init; }
}

public sealed class CatalogInventoryMobileSqlRow
{
    public string Outcome { get; init; } = string.Empty;
    public int ProductId { get; init; }
    public Guid? OperationId { get; init; }
    public long? MovementId { get; init; }
    public decimal? OnHandQuantity { get; init; }
    public Guid? LeaseToken { get; init; }
    public long? LeaseGeneration { get; init; }
    public bool? HasPhoto { get; init; }
    public byte[]? PhotoSha256 { get; init; }
    public string? SmallImagePath { get; init; }
    public string? LargeImagePath { get; init; }
    public string? PreviousSmallImagePath { get; init; }
    public string? PreviousLargeImagePath { get; init; }
    public string? ImageName { get; init; }
    public string? OperationState { get; init; }
    public string? LastErrorCode { get; init; }
    public long? ImageId { get; init; }
}

public sealed record CatalogInventoryMobileResponse(
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("productId")] int? ProductId,
    [property: JsonPropertyName("operationId")] Guid? OperationId,
    [property: JsonPropertyName("movementId")] long? MovementId,
    [property: JsonPropertyName("onHandQuantity")] decimal? OnHandQuantity,
    [property: JsonPropertyName("leaseToken")] Guid? LeaseToken,
    [property: JsonPropertyName("leaseGeneration")] long? LeaseGeneration,
    [property: JsonPropertyName("hasPhoto")] bool? HasPhoto,
    [property: JsonPropertyName("imageId")] long? ImageId,
    [property: JsonPropertyName("operationState")] string? OperationState);

public sealed record CatalogStockBalanceUpdateResponse(
    [property: JsonPropertyName("productId")] int ProductId,
    [property: JsonPropertyName("movementId")] long? MovementId,
    [property: JsonPropertyName("onHandQuantity")] decimal OnHandQuantity,
    [property: JsonPropertyName("movementType")] string? MovementType,
    [property: JsonPropertyName("quantityChange")] decimal QuantityChange,
    [property: JsonPropertyName("alreadyApplied")] bool AlreadyApplied);

public static class CatalogStockBalanceResponseMapper
{
    public static CatalogStockBalanceUpdateResponse Map(
        CatalogStockBalanceUpdateRow row,
        CatalogStockBalanceUpdateRequest request)
    {
        var delta = request.TargetOnHandQuantity!.Value - request.ExpectedOnHandQuantity!.Value;
        var isNoOp = row.Outcome == "NO_OP";
        if (row.Outcome is not ("APPLIED" or "REPLAY" or "NO_OP"))
            throw new DataException("Stock balance procedure returned an unsupported outcome.");

        return new CatalogStockBalanceUpdateResponse(
            row.ProductId,
            row.MovementId,
            row.OnHandQuantity,
            isNoOp || delta == 0 ? null : delta > 0 ? "MANUAL_ENTRY" : "MANUAL_EXIT",
            isNoOp ? 0 : delta,
            row.Outcome == "REPLAY");
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogCostUpdateRequest : IValidatableObject
{
    [JsonPropertyName("productId"), Required, Range(1, int.MaxValue)]
    public int? ProductId { get; init; }
    [JsonPropertyName("cost"), Required, Range(typeof(decimal), "0", "9999999999999999.99")]
    public decimal? Cost { get; init; }

    [JsonPropertyName("preciosEsperados"), Required, MinLength(1)]
    public IReadOnlyList<CatalogExpectedPriceRequest>? PreciosEsperados { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (PreciosEsperados is not null && PreciosEsperados.Where(row => row?.PriceId is not null)
            .GroupBy(row => row.PriceId!.Value).Any(group => group.Count() > 1))
            yield return new ValidationResult("Cada priceId debe aparecer una sola vez.", [nameof(PreciosEsperados)]);
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogExpectedPriceRequest
{
    [JsonPropertyName("priceId"), Required, Range(1, int.MaxValue)]
    public int? PriceId { get; init; }

    [JsonPropertyName("cost"), Required, Range(typeof(decimal), "0", "9999999999999999.99")]
    public decimal? Cost { get; init; }

    [JsonPropertyName("price"), Required, Range(typeof(decimal), "0", "9999999999999999.99")]
    public decimal? Price { get; init; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogBrandUpdateRequest
{
    [JsonPropertyName("productId"), Required, Range(1, int.MaxValue)]
    public int? ProductId { get; init; }
    [JsonPropertyName("brandId"), Required, Range(1, int.MaxValue)]
    public int? BrandId { get; init; }

    [JsonPropertyName("brandIdEsperado"), Required, Range(1, int.MaxValue)]
    public int? BrandIdEsperado { get; init; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogBrandListRequest
{
    [JsonPropertyName("buscar"), StringLength(200)]
    public string? Buscar { get; init; }
}

public sealed record CatalogBrand(
    [property: JsonPropertyName("brandId")] int BrandId,
    [property: JsonPropertyName("nombre")] string Nombre,
    [property: JsonPropertyName("descripcion")] string Descripcion);
public sealed record CatalogBrandRow(int Id, string Nombre, string Descripcion);
public sealed record CatalogCostUpdateRow(int PriceId, int PriceListId, decimal Cost, decimal CostWithTax, decimal Price);
public sealed record CatalogCostUpdateResponse(int ProductId, IReadOnlyList<CatalogCostUpdateRow> Precios);
public sealed record CatalogBrandUpdateResponse(int ProductId, int BrandId, string Nombre);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogFamilyPriceListsRequest
{
    [JsonPropertyName("familyId"), Range(1, int.MaxValue)]
    public int? FamilyId { get; init; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogCreateProductRequest : IValidatableObject
{
    [JsonPropertyName("codigoBusqueda"), Required, StringLength(100)]
    public string? CodigoBusqueda { get; init; }
    [JsonPropertyName("descripcionPrincipal"), Required, StringLength(500)]
    public string? DescripcionPrincipal { get; init; }
    [JsonPropertyName("familyId"), Required, Range(1, int.MaxValue)]
    public int? FamilyId { get; init; }
    [JsonPropertyName("brandId"), Required, Range(1, int.MaxValue)]
    public int? BrandId { get; init; }
    [JsonPropertyName("cost"), Required, Range(typeof(decimal), "0.01", "9999999999999999.99")]
    public decimal? Cost { get; init; }
    [JsonPropertyName("priceListIds"), Required, MinLength(1)]
    public IReadOnlyList<int>? PriceListIds { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Cost.HasValue && decimal.Round(Cost.Value, 2) != Cost.Value)
            yield return new ValidationResult("El costo admite hasta dos decimales.", [nameof(Cost)]);
        if (PriceListIds is not null && (PriceListIds.Any(id => id <= 0)
            || PriceListIds.Distinct().Count() != PriceListIds.Count))
            yield return new ValidationResult("Las listas deben ser positivas y no repetirse.", [nameof(PriceListIds)]);
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogCreateProductDetailRequest : IValidatableObject
{
    [JsonPropertyName("codigoBusqueda"), Required, StringLength(100)]
    public string? CodigoBusqueda { get; init; }
    [JsonPropertyName("descripcionPrincipal"), Required, StringLength(500)]
    public string? DescripcionPrincipal { get; init; }
    [JsonPropertyName("brandId"), Required, Range(1, int.MaxValue)]
    public int? BrandId { get; init; }
    [JsonPropertyName("cost"), Required, Range(typeof(decimal), "0.01", "9999999999999999.99")]
    public decimal? Cost { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Cost.HasValue && decimal.Round(Cost.Value, 2) != Cost.Value)
            yield return new ValidationResult("El costo admite hasta dos decimales.", [nameof(Cost)]);
    }
}

public sealed record CatalogFamily(int FamilyId, string Nombre, string Descripcion);
public sealed record CatalogPriceList(int PriceListId, string Nombre, decimal Factor, bool IncludesVat);
public sealed record CatalogFamilyPriceListsResponse(
    IReadOnlyList<CatalogFamily> Familias, IReadOnlyList<CatalogPriceList> Listas);
public sealed record CatalogCreatePrice(int PriceId, int PriceListId, decimal Factor, bool IncludesVat,
    decimal Cost, decimal CostWithTax, decimal Price);
public sealed record CatalogCreateProductResponse(int ProductFamilyId, int ProductId, int FamilyId, int BrandId,
    string CodigoBusqueda, string DescripcionPrincipal, IReadOnlyList<CatalogCreatePrice> Precios);
public sealed record CatalogCreateProductRow(int ProductFamilyId, int ProductId, int FamilyId, int BrandId,
    string CodigoBusqueda, string DescripcionPrincipal, int PriceListId, decimal Factor, bool IncludesVat,
    decimal Cost, decimal CostWithTax, decimal Price, int PriceId);
public sealed record CatalogFamilyRow(int FamilyId, string Nombre, string Descripcion);
public sealed record CatalogPriceListRow(int PriceListId, string Nombre, decimal Factor, bool IncludesVat);

public sealed class HinebaCatalogOperationException(string code, string message, int statusCode) : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public static class CatalogSearchResponseMapper
{
    public static CatalogSearchResponse Map(
        CatalogSummaryRow summary, IReadOnlyList<CatalogNamedId> families, IReadOnlyList<CatalogNamedId> brands,
        CatalogPaginationRow pagination, IReadOnlyList<CatalogGroupRow> groups,
        IReadOnlyList<CatalogFacetRow> groupFamilies, IReadOnlyList<CatalogFacetRow> groupBrands,
        CatalogSearchRequest request) =>
        Map(summary, families, brands, pagination, groups, groupFamilies, groupBrands,
            Array.Empty<CatalogPendingMovementRow>(), request);

    public static CatalogSearchResponse Map(
        CatalogSummaryRow summary,
        IReadOnlyList<CatalogNamedId> families,
        IReadOnlyList<CatalogNamedId> brands,
        CatalogPaginationRow pagination,
        IReadOnlyList<CatalogGroupRow> groups,
        IReadOnlyList<CatalogFacetRow> groupFamilies,
        IReadOnlyList<CatalogFacetRow> groupBrands,
        IReadOnlyList<CatalogPendingMovementRow> pendingMovements,
        CatalogSearchRequest request)
    {
        var familyLookup = groupFamilies
            .GroupBy(row => (row.Codigo, row.Descripcion))
            .ToDictionary(group => group.Key, group => (IReadOnlyList<CatalogNamedId>)group
                .Select(row => new CatalogNamedId(row.Id, row.Nombre))
                .DistinctBy(item => item.Id)
                .ToArray());
        var brandLookup = groupBrands
            .GroupBy(row => (row.Codigo, row.Descripcion))
            .ToDictionary(group => group.Key, group => (IReadOnlyList<CatalogNamedId>)group
                .Select(row => new CatalogNamedId(row.Id, row.Nombre))
                .DistinctBy(item => item.Id)
                .ToArray());

        var productGroups = groups.Select(group =>
        {
            var key = (group.Codigo, group.Descripcion);
            return new CatalogProductGroup(
                group.Codigo,
                group.Descripcion,
                familyLookup.GetValueOrDefault(key, Array.Empty<CatalogNamedId>()),
                brandLookup.GetValueOrDefault(key, Array.Empty<CatalogNamedId>()),
                group.TotalOpciones,
                group.TotalMarcas,
                group.GeneralQuantity,
                pendingMovements.Where(item => item.Codigo == group.Codigo && item.Descripcion == group.Descripcion)
                    .Select(item => item.MovementId).Distinct(StringComparer.Ordinal).ToArray(),
                pendingMovements.Where(item => item.Codigo == group.Codigo && item.Descripcion == group.Descripcion)
                    .Select(item => item.ActorName).Where(name => !string.IsNullOrWhiteSpace(name))
                    .Distinct(StringComparer.OrdinalIgnoreCase).Cast<string>().ToArray());
        }).ToArray();

        var filtersApplied = pagination.ModoConsulta == "filtros";
        var textApplied = pagination.ModoConsulta == "texto";
        return new CatalogSearchResponse(
            new CatalogSummary(summary.Productos, summary.Familias, summary.Marcas),
            new CatalogAvailableFilters(families, brands),
            new CatalogAppliedCriteria(
                pagination.ModoConsulta,
                textApplied ? request.Texto?.Trim(' ') ?? string.Empty : string.Empty,
                filtersApplied ? request.FamilyId : null,
                filtersApplied ? request.BrandId : null,
                filtersApplied && request.SoloVariasOpciones!.Value,
                filtersApplied && request.SoloConCosto!.Value,
                !filtersApplied || request.Activo!.Value,
                request.Pagina!.Value,
                request.TamanoPagina!.Value,
                request.SoloInventarioPendiente),
            productGroups,
            new CatalogPagination(pagination.Pagina, pagination.TamanoPagina, pagination.TotalGrupos, pagination.TotalPaginas));
    }

    public static CatalogRecentSearch Map(CatalogRecentSearchRow row) =>
        new(row.Texto, new DateTimeOffset(DateTime.SpecifyKind(row.UltimaBusquedaUtc, DateTimeKind.Utc)));
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogAdminListRequest : IValidatableObject
{
    [JsonPropertyName("busqueda"), StringLength(500)]
    public string? Busqueda { get; init; }

    [JsonPropertyName("estado"), Required, RegularExpression("^(Todos|Activos|BajaLogica)$")]
    public string? Estado { get; init; }

    [JsonPropertyName("pagina"), Required, Range(1, int.MaxValue)]
    public int? Pagina { get; init; }

    [JsonPropertyName("tamanoPagina"), Required, Range(1, 100)]
    public int? TamanoPagina { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Busqueda?.Length > 500)
            yield return new ValidationResult("La búsqueda no debe exceder 500 caracteres.", [nameof(Busqueda)]);
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogAdminSaveRequest : IValidatableObject
{
    [JsonPropertyName("id"), Range(1, int.MaxValue)]
    public int? Id { get; init; }

    [JsonPropertyName("nombre"), Required, StringLength(200)]
    public string? Nombre { get; init; }

    [JsonPropertyName("descripcion"), StringLength(500)]
    public string? Descripcion { get; init; }

    [JsonPropertyName("estado"), Required]
    public bool? Estado { get; init; }

    [JsonPropertyName("expectedLastModifiedAtUtc")]
    public DateTimeOffset? ExpectedLastModifiedAtUtc { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Nombre))
            yield return new ValidationResult("El nombre es obligatorio.", [nameof(Nombre)]);
        else if (Nombre.Trim().Length > 200)
            yield return new ValidationResult("El nombre no debe exceder 200 caracteres.", [nameof(Nombre)]);
        if (Id is null && Estado != true)
            yield return new ValidationResult("Un registro nuevo debe quedar activo.", [nameof(Estado)]);
        if (Id is null && ExpectedLastModifiedAtUtc is not null)
            yield return new ValidationResult("El alta no acepta una fecha de concurrencia.", [nameof(ExpectedLastModifiedAtUtc)]);
        if (ExpectedLastModifiedAtUtc is { } expected && expected.Offset != TimeSpan.Zero)
            yield return new ValidationResult("La fecha esperada debe expresarse en UTC.", [nameof(ExpectedLastModifiedAtUtc)]);
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogAdminDeactivateRequest : IValidatableObject
{
    [JsonPropertyName("id"), Required, Range(1, int.MaxValue)]
    public int? Id { get; init; }

    [JsonPropertyName("expectedLastModifiedAtUtc")]
    public DateTimeOffset? ExpectedLastModifiedAtUtc { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ExpectedLastModifiedAtUtc is { } expected && expected.Offset != TimeSpan.Zero)
            yield return new ValidationResult("La fecha esperada debe expresarse en UTC.", [nameof(ExpectedLastModifiedAtUtc)]);
    }
}

public sealed record CatalogAdminSummary(
    [property: JsonPropertyName("total")] long Total,
    [property: JsonPropertyName("activas")] long Activas,
    [property: JsonPropertyName("bajasLogicas")] long BajasLogicas);

public sealed record CatalogAdminEntry(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("nombre")] string Nombre,
    [property: JsonPropertyName("descripcion")] string? Descripcion,
    [property: JsonPropertyName("referenciasAsociadas")] long ReferenciasAsociadas,
    [property: JsonPropertyName("estado")] string Estado,
    [property: JsonPropertyName("ultimaModificacionUtc")] DateTimeOffset? UltimaModificacionUtc);

public sealed record CatalogAdminPage(
    [property: JsonPropertyName("items")] IReadOnlyList<CatalogAdminEntry> Items,
    [property: JsonPropertyName("totalFiltrado")] long TotalFiltrado,
    [property: JsonPropertyName("pagina")] int Pagina,
    [property: JsonPropertyName("tamanoPagina")] int TamanoPagina,
    [property: JsonPropertyName("totalPaginas")] int TotalPaginas,
    [property: JsonPropertyName("rangoInicio")] long RangoInicio,
    [property: JsonPropertyName("rangoFin")] long RangoFin,
    [property: JsonPropertyName("resumen")] CatalogAdminSummary Resumen);

public sealed record CatalogAdminPageHeader(long Total, long Activas, long BajasLogicas, long TotalFiltrado);
public sealed record CatalogAdminEntryRow(int Id, string Nombre, string? Descripcion,
    long ReferenciasAsociadas, bool Activo, DateTime? UltimaModificacionUtc, long TotalFiltrado);

public static class CatalogAdminMapper
{
    public static CatalogAdminPage Map(CatalogAdminPageHeader header,
        IReadOnlyList<CatalogAdminEntryRow> rows, int page, int pageSize)
    {
        var totalPages = header.TotalFiltrado == 0 ? 0 : (int)Math.Ceiling((double)header.TotalFiltrado / pageSize);
        var entries = rows.Select(row => new CatalogAdminEntry(row.Id, row.Nombre, row.Descripcion,
            row.ReferenciasAsociadas, row.Activo ? "Activa" : "Baja lógica", row.UltimaModificacionUtc is null
                ? null
                : new DateTimeOffset(DateTime.SpecifyKind(row.UltimaModificacionUtc.Value, DateTimeKind.Utc)))
        ).ToArray();
        var start = entries.Length == 0 ? 0 : (long)(page - 1) * pageSize + 1;
        var end = entries.Length == 0 ? 0 : start + entries.Length - 1;
        return new CatalogAdminPage(entries, header.TotalFiltrado, page, pageSize, totalPages, start, end,
            new CatalogAdminSummary(header.Total, header.Activas, header.BajasLogicas));
    }
}
