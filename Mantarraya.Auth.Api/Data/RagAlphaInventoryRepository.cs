using System.Data;
using System.Text.Json;
using Dapper;
using Mantarraya.Auth.Api.Models.Inventory;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public interface IRagAlphaInventoryRepository
{
    Task<AlphaInventoryImportResponse> ImportAsync(AlphaInventoryImportRequest request, CancellationToken cancellationToken);
    Task<AlphaInventoryStatusResponse?> GetStatusAsync(long idImportacion, CancellationToken cancellationToken);
}

public sealed class RagAlphaInventoryRepository : IRagAlphaInventoryRepository
{
    private const string StartProcedure = "[HINEBA].[SP_INICIAR_IMPORTACION_ALPHA_INVENTARIO]";
    private const string ReceiveProcedure = "[HINEBA].[SP_RECIBIR_LOTE_ALPHA_INVENTARIO]";
    private const string CompleteProcedure = "[HINEBA].[SP_COMPLETAR_IMPORTACION_ALPHA_INVENTARIO]";
    private const string StatusProcedure = "[HINEBA].[SP_CONSULTAR_IMPORTACION_ALPHA_INVENTARIO]";
    private static readonly JsonSerializerOptions BiJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _connectionString;

    public RagAlphaInventoryRepository(IConfiguration config)
    {
        _connectionString = config["Sql:ConnectionString"]
            ?? config.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Missing SQL configuration for RAG-INVENTORY.");
    }

    public async Task<AlphaInventoryImportResponse> ImportAsync(
        AlphaInventoryImportRequest request,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            var start = await connection.QuerySingleAsync<ImportRow>(new CommandDefinition(
                StartProcedure,
                new
                {
                    NombreArchivo = request.NombreArchivo,
                    HashSHA256 = request.HashSha256.ToUpperInvariant(),
                    UrlAcceso = request.UrlAcceso,
                    UrlModulo = request.UrlModulo,
                    PeriodoAlpha = request.PeriodoAlpha,
                    TotalLineasDetectadas = request.TotalLineas,
                    TipoCarga = NormalizeTipoCarga(request.TipoCarga)
                },
                transaction,
                commandType: CommandType.StoredProcedure,
                cancellationToken: cancellationToken));

            if (start.EsDuplicada)
            {
                await transaction.CommitAsync(cancellationToken);
                return ToResponse(start, esDuplicada: true);
            }

            var tipoCarga = NormalizeTipoCarga(request.TipoCarga);
            var total = tipoCarga == "ALMACEN_BI" ? request.ProductosBi.Count : request.Lineas.Count;
            for (var offset = 0; offset < total; offset += 100)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var lote = tipoCarga == "ALMACEN_BI"
                    ? Array.Empty<AlphaInventoryLineRequest>()
                    : request.Lineas.Skip(offset).Take(100).ToArray();
                var loteBi = tipoCarga == "ALMACEN_BI"
                    ? JsonSerializer.Serialize(request.ProductosBi.Skip(offset).Take(100), BiJsonOptions)
                    : null;
                var command = new CommandDefinition(
                    ReceiveProcedure,
                    new
                    {
                        IdImportacion = start.IdImportacion,
                        Lote = CreateTable(lote).AsTableValuedParameter("[HINEBA].[TVP_ALPHA_INVENTARIO_STAGING]"),
                        TipoCarga = tipoCarga,
                        LoteBI = loteBi
                    },
                    transaction,
                    commandType: CommandType.StoredProcedure,
                    cancellationToken: cancellationToken);
                await connection.ExecuteAsync(command);
            }

            var completed = await connection.QuerySingleAsync<ImportRow>(new CommandDefinition(
                CompleteProcedure,
                new { IdImportacion = start.IdImportacion },
                transaction,
                commandType: CommandType.StoredProcedure,
                cancellationToken: cancellationToken));

            await transaction.CommitAsync(cancellationToken);
            return ToResponse(completed, esDuplicada: false);
        }
        catch
        {
            try
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            catch
            {
                // Preserve the original failure; SQL diagnostics are not returned to the client.
            }

            throw;
        }
    }

    public async Task<AlphaInventoryStatusResponse?> GetStatusAsync(
        long idImportacion,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        var row = await connection.QuerySingleOrDefaultAsync<StatusRow>(new CommandDefinition(
            StatusProcedure,
            new { IdImportacion = idImportacion },
            commandType: CommandType.StoredProcedure,
            cancellationToken: cancellationToken));

        return row is null ? null : new AlphaInventoryStatusResponse(
            row.IdImportacion, row.NombreArchivo, row.HashSHA256, row.UrlAcceso, row.UrlModulo,
            row.PeriodoAlpha, row.FechaInicio, row.FechaFin, row.Estado, row.TotalLineasDetectadas,
            row.TotalRecibidas, row.TotalRechazadas, row.Diagnostico, row.TipoCarga);
    }

    private static DataTable CreateTable(IEnumerable<AlphaInventoryLineRequest> lines)
    {
        var table = new DataTable();
        table.Columns.Add("NumeroLinea", typeof(int));
        table.Columns.Add("Almacen", typeof(string));
        table.Columns.Add("ProductoAlphaId", typeof(string));
        table.Columns.Add("ExistenciaFisica", typeof(decimal));
        table.Columns.Add("LineaOriginal", typeof(string));

        foreach (var line in lines)
        {
            table.Rows.Add(line.NumeroLinea, line.Almacen, line.ProductoAlphaId,
                line.ExistenciaFisica, line.LineaOriginal);
        }

        return table;
    }

    private static AlphaInventoryImportResponse ToResponse(ImportRow row, bool esDuplicada) => new(
        row.IdImportacion, row.Estado, row.TotalLineasDetectadas, row.TotalRecibidas,
        row.TotalRechazadas, esDuplicada, row.FechaInicio, row.FechaFin, row.Diagnostico, row.TipoCarga);

    private static string NormalizeTipoCarga(string? value) =>
        string.Equals(value?.Trim(), "ALMACEN_BI", StringComparison.OrdinalIgnoreCase) ? "ALMACEN_BI" : "ALMACEN";

    private sealed class ImportRow
    {
        public long IdImportacion { get; set; }
        public string Estado { get; set; } = string.Empty;
        public bool EsDuplicada { get; set; }
        public string TipoCarga { get; set; } = "ALMACEN";
        public int TotalLineasDetectadas { get; set; }
        public int TotalRecibidas { get; set; }
        public int TotalRechazadas { get; set; }
        public DateTime FechaInicio { get; set; }
        public DateTime? FechaFin { get; set; }
        public string? Diagnostico { get; set; }
    }

    private sealed class StatusRow
    {
        public long IdImportacion { get; set; }
        public string NombreArchivo { get; set; } = string.Empty;
        public string HashSHA256 { get; set; } = string.Empty;
        public string UrlAcceso { get; set; } = string.Empty;
        public string UrlModulo { get; set; } = string.Empty;
        public string PeriodoAlpha { get; set; } = string.Empty;
        public DateTime FechaInicio { get; set; }
        public DateTime? FechaFin { get; set; }
        public string Estado { get; set; } = string.Empty;
        public string TipoCarga { get; set; } = "ALMACEN";
        public int TotalLineasDetectadas { get; set; }
        public int TotalRecibidas { get; set; }
        public int TotalRechazadas { get; set; }
        public string? Diagnostico { get; set; }
    }
}
