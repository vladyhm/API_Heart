using System.Data;
using Dapper;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public sealed class RoleRegistrationRepository
{
    private readonly string _connectionString;

    public RoleRegistrationRepository(IConfiguration configuration)
    {
        _connectionString = configuration["Sql:ConnectionString"] ?? configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Missing SQL configuration for role registration.");
    }

    private SqlConnection CreateConnection() => new(_connectionString);

    public Task<RoleRegistrationOperationRow?> OpenAsync(Guid userId, Guid sessionApplicationId, Guid creationRequestId, CancellationToken ct) =>
        QueryAsync("OPEN", userId, sessionApplicationId, new { CreationRequestId = creationRequestId }, ct);

    public Task<RoleRegistrationOperationRow?> CaptureAsync(Guid userId, Guid sessionApplicationId, RoleRegistrationCaptureRequest request, CancellationToken ct) =>
        QueryAsync("CAPTURE", userId, sessionApplicationId, new { request.OperationId, request.ConversationId, request.ViewId,
            ExpectedRevision = request.Revision, request.Field, request.Value }, ct);

    public Task<RoleRegistrationOperationRow?> ViewAsync(Guid userId, Guid sessionApplicationId, RoleRegistrationViewRequest request, CancellationToken ct) =>
        QueryAsync("VIEW", userId, sessionApplicationId, new { request.OperationId, request.ConversationId, request.ViewId }, ct);

    public Task<RoleRegistrationOperationRow?> ConfirmAsync(Guid userId, Guid sessionApplicationId, RoleRegistrationActionRequest request, CancellationToken ct) =>
        QueryAsync("CONFIRM", userId, sessionApplicationId, new { request.OperationId, ExpectedRevision = request.Revision }, ct);

    public Task<RoleRegistrationOperationRow?> StatusAsync(Guid userId, Guid sessionApplicationId, RoleRegistrationStatusRequest request, CancellationToken ct) =>
        QueryAsync("STATUS", userId, sessionApplicationId, new { request.OperationId }, ct);

    public Task<RoleRegistrationOperationRow?> CancelAsync(Guid userId, Guid sessionApplicationId, RoleRegistrationCancelRequest request, CancellationToken ct) =>
        QueryAsync("CANCEL", userId, sessionApplicationId, new { request.OperationId, request.ConversationId, request.ViewId }, ct);

    private async Task<RoleRegistrationOperationRow?> QueryAsync(string action, Guid userId, Guid sessionApplicationId, object parameters, CancellationToken ct)
    {
        var values = new DynamicParameters(parameters);
        values.Add("Action", action, DbType.AnsiString, size: 16);
        values.Add("OperatorUserId", userId, DbType.Guid);
        values.Add("OperatorApplicationId", sessionApplicationId, DbType.Guid);
        await using var db = CreateConnection();
        return await db.QuerySingleOrDefaultAsync<RoleRegistrationOperationRow>(new CommandDefinition(
            "MARVIRTUAL.Chat_RoleRegistration", values, commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }

    public sealed class RoleRegistrationOperationRow
    {
        public Guid? OperationId { get; set; }
        public Guid? ConversationId { get; set; }
        public Guid? ViewId { get; set; }
        public int? Revision { get; set; }
        public string? Status { get; set; }
        public string? CurrentStep { get; set; }
        public Guid? TargetApplicationId { get; set; }
        public string? Name { get; set; }
        public string? Description { get; set; }
        public int? ResultRoleId { get; set; }
        public DateTime? ExpiresAtUtc { get; set; }
    }
}
