using System.Data;
using Dapper;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public sealed class ScreenRegistrationRepository
{
    private readonly string _connectionString;

    public ScreenRegistrationRepository(IConfiguration configuration)
    {
        _connectionString = configuration["Sql:ConnectionString"] ?? configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Missing SQL configuration for screen registration.");
    }

    private SqlConnection CreateConnection() => new(_connectionString);

    public async Task<IReadOnlyList<ScreenApplicationOption>> SearchActiveApplicationsAsync(string query, CancellationToken ct)
    {
        await using var db = CreateConnection();
        var items = await db.QueryAsync<ScreenApplicationOption>(new CommandDefinition(
            "MARVIRTUAL.ScreenRegistration_SearchApplications", new { Query = query },
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
        return items.AsList();
    }

    public Task<ScreenRegistrationOperationRow?> OpenAsync(Guid userId, Guid sessionApplicationId,
        Guid creationRequestId, CancellationToken ct) => QueryAsync(
        "MARVIRTUAL.ScreenRegistration_Open",
        new { OperatorUserId = userId, SessionApplicationId = sessionApplicationId, CreationRequestId = creationRequestId }, ct);

    public Task<ScreenRegistrationOperationRow?> CaptureAsync(Guid userId, Guid sessionApplicationId,
        ScreenRegistrationCaptureRequest request, CancellationToken ct) => QueryAsync(
        "MARVIRTUAL.ScreenRegistration_Capture",
        new { OperatorUserId = userId, SessionApplicationId = sessionApplicationId,
            request.OperationId, request.ConversationId, request.ViewId, ExpectedRevision = request.Revision,
            request.Field, request.Value }, ct);

    public Task<ScreenRegistrationOperationRow?> ViewAsync(Guid userId, Guid sessionApplicationId,
        ScreenRegistrationViewRequest request, CancellationToken ct) => QueryAsync(
        "MARVIRTUAL.ScreenRegistration_View",
        new { OperatorUserId = userId, SessionApplicationId = sessionApplicationId,
            request.OperationId, request.ConversationId, request.ViewId }, ct);

    public async Task<ScreenRegistrationOperationRow?> ConfirmAsync(Guid userId, Guid sessionApplicationId,
        ScreenRegistrationActionRequest request, CancellationToken ct)
    {
        var row = await QueryAsync("MARVIRTUAL.ScreenRegistration_Confirm",
            new { OperatorUserId = userId, SessionApplicationId = sessionApplicationId,
                request.OperationId, request.ConversationId, request.ViewId, ExpectedRevision = request.Revision }, ct);
        if (row is not null)
        {
            // The confirmed SP intentionally returns only terminal status + ResultScreenId.
            // These identifiers are copied from the validated request, not from SQL/body actor data.
            row.OperationId = request.OperationId;
            row.ConversationId = request.ConversationId;
            row.ViewId = request.ViewId;
            row.CurrentStep = "DONE";
            row.Revision ??= request.Revision;
        }
        return row;
    }

    public Task<ScreenRegistrationOperationRow?> StatusAsync(Guid userId, Guid sessionApplicationId,
        ScreenRegistrationStatusRequest request, CancellationToken ct) => QueryAsync(
        "MARVIRTUAL.ScreenRegistration_Status",
        new { OperatorUserId = userId, SessionApplicationId = sessionApplicationId, request.OperationId }, ct);

    public async Task<ScreenRegistrationOperationRow?> CancelAsync(Guid userId, Guid sessionApplicationId,
        ScreenRegistrationCancelRequest request, CancellationToken ct)
    {
        var row = await QueryAsync("MARVIRTUAL.ScreenRegistration_Cancel",
            new { OperatorUserId = userId, SessionApplicationId = sessionApplicationId,
                request.OperationId, request.ConversationId, request.ViewId }, ct);
        if (row is not null)
        {
            row.OperationId = request.OperationId;
            row.ConversationId = request.ConversationId;
            row.ViewId = request.ViewId;
        }
        return row;
    }

    private async Task<ScreenRegistrationOperationRow?> QueryAsync(string procedure, object parameters, CancellationToken ct)
    {
        await using var db = CreateConnection();
        return await db.QuerySingleOrDefaultAsync<ScreenRegistrationOperationRow>(new CommandDefinition(
            procedure, parameters, commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }

    public sealed class ScreenRegistrationOperationRow
    {
        public Guid? OperationId { get; set; }
        public Guid? ConversationId { get; set; }
        public Guid? ViewId { get; set; }
        public string? CurrentStep { get; set; }
        public string? Status { get; set; }
        public int? Revision { get; set; }
        public Guid? TargetApplicationId { get; set; }
        public string? Code { get; set; }
        public string? Route { get; set; }
        public string? Title { get; set; }
        public int? SortOrder { get; set; }
        public int? ResultScreenId { get; set; }
        public DateTime? ExpiresAtUtc { get; set; }
    }
}
