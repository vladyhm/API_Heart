using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public sealed class RagInventoryRepository
{
    private readonly string _connectionString;
    private readonly string _updateInventoryProcedure;
    private readonly string _updatePriceQuantityProcedure;
    private readonly Guid _applicationId;

    public RagInventoryRepository(IConfiguration config)
    {
        _connectionString = config["Sql:ConnectionString"]
            ?? config.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Missing Sql:ConnectionString configuration.");

        _updateInventoryProcedure = config["Rag:Inventory:UpdateStoredProcedure"]
            ?? "[REFA].[UpdateInventoryFromJson]";

        _updatePriceQuantityProcedure = config["Rag:Inventory:UpdatePriceQuantityStoredProcedure"]
            ?? "[REFA].[UpdatePriceQuantityFromJson]";

        if (!Guid.TryParse(config["Auth:ApplicationId"], out _applicationId))
        {
            throw new InvalidOperationException("Missing or invalid Auth:ApplicationId configuration.");
        }
    }

    public async Task<InventoryUpdateResult> UpdateInventoryAsync(
        string payloadJson,
        Guid requestedByUserId,
        string requestedByEmail,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var parameters = new DynamicParameters();
        parameters.Add("@payload_json", payloadJson, DbType.String);
        parameters.Add("@requested_by_user_id", requestedByUserId, DbType.Guid);
        parameters.Add("@requested_by_email", requestedByEmail, DbType.String);

        var command = new CommandDefinition(
            _updateInventoryProcedure,
            parameters,
            commandType: CommandType.StoredProcedure,
            cancellationToken: cancellationToken);

        using var results = await connection.QueryMultipleAsync(command);
        var summary = await results.ReadSingleAsync<InventoryUpdateSummary>();
        var successfulItems = (await results.ReadAsync<SuccessfulInventoryItem>()).AsList();
        var failedItems = (await results.ReadAsync<FailedInventoryItem>()).AsList();

        return new InventoryUpdateResult(summary, successfulItems, failedItems);
    }

    public async Task<PriceQuantityUpdateResult> UpdatePriceQuantityAsync(
        string payloadJson,
        Guid requestedByUserId,
        string requestedByEmail,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var parameters = new DynamicParameters();
        parameters.Add("@payload_json", payloadJson, DbType.String);
        parameters.Add("@requested_by_user_id", requestedByUserId, DbType.Guid);
        parameters.Add("@requested_by_email", requestedByEmail, DbType.String);
        parameters.Add("@application_id", _applicationId, DbType.Guid);

        var command = new CommandDefinition(
            _updatePriceQuantityProcedure,
            parameters,
            commandType: CommandType.StoredProcedure,
            cancellationToken: cancellationToken);

        using var results = await connection.QueryMultipleAsync(command);
        var summary = await results.ReadSingleAsync<InventoryUpdateSummary>();
        var notFound = (await results.ReadAsync<PriceQuantityNotFoundItem>()).AsList();

        return new PriceQuantityUpdateResult(summary, notFound);
    }

    public sealed record InventoryUpdateResult(
        InventoryUpdateSummary Summary,
        IReadOnlyList<SuccessfulInventoryItem> SuccessfulItems,
        IReadOnlyList<FailedInventoryItem> FailedItems);

    public sealed class SuccessfulInventoryItem
    {
        public int PartId { get; set; }
        public string Clave2 { get; set; } = string.Empty;
        public decimal PreviousPrice { get; set; }
        public decimal NewPrice { get; set; }
    }

    public sealed class FailedInventoryItem
    {
        public string Clave2 { get; set; } = string.Empty;
    }

    public sealed record PriceQuantityUpdateResult(
        InventoryUpdateSummary Summary,
        IReadOnlyList<PriceQuantityNotFoundItem> NotFoundItems);

    public sealed class PriceQuantityNotFoundItem
    {
        [System.Text.Json.Serialization.JsonPropertyName("CLAVE2")]
        public string Clave2 { get; set; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("PRODUCTO")]
        public string Producto { get; set; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("EXISTENCIA")]
        public int Existencia { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("COSTO")]
        public decimal Costo { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("motivo")]
        public string Motivo { get; set; } = string.Empty;
    }

    public sealed class InventoryUpdateSummary
    {
        public long InventoryImportId { get; set; }
        public int ReceivedItems { get; set; }
        public int MatchedItems { get; set; }
        public int UnmatchedItems { get; set; }
        public int MatchedParts { get; set; }
        public int UpdatedParts { get; set; }
        public int ChangedFields { get; set; }
    }
}
