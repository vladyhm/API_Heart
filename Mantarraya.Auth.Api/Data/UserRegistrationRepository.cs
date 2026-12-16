using System.Data;
using System.Text.Json;
using Dapper;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public sealed class UserRegistrationRepository(IConfiguration configuration)
{
    private readonly string _connectionString = configuration["Sql:ConnectionString"] ?? configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Missing SQL configuration for user registration.");

    private SqlConnection CreateConnection() => new(_connectionString);

    public Task<UserRegistrationOperationRow?> OpenAsync(Guid userId, Guid sessionApplicationId, Guid creationRequestId, CancellationToken ct) =>
        QueryAsync("OPEN", userId, sessionApplicationId, new { CreationRequestId = creationRequestId }, ct);

    public Task<UserRegistrationOperationRow?> CaptureAsync(Guid userId, Guid sessionApplicationId, UserRegistrationCaptureRequest request, CancellationToken ct) =>
        QueryAsync("CAPTURE", userId, sessionApplicationId, new { request.OperationId, request.ConversationId, request.ViewId,
            ExpectedRevision = request.Revision, request.Field, request.Value }, ct);

    public Task<UserRegistrationOperationRow?> ViewAsync(Guid userId, Guid sessionApplicationId, UserRegistrationActionRequest request, CancellationToken ct) =>
        QueryAsync("VIEW", userId, sessionApplicationId, new { request.OperationId, request.ConversationId, request.ViewId }, ct);

    public Task<UserRegistrationOperationRow?> StatusAsync(Guid userId, Guid sessionApplicationId, Guid operationId, CancellationToken ct) =>
        QueryAsync("STATUS", userId, sessionApplicationId, new { OperationId = operationId }, ct);

    public Task<UserRegistrationOperationRow?> CancelAsync(Guid userId, Guid sessionApplicationId, UserRegistrationActionRequest request, CancellationToken ct) =>
        QueryAsync("CANCEL", userId, sessionApplicationId, new { request.OperationId, request.ConversationId, request.ViewId }, ct);

    public Task<UserRegistrationOperationRow?> ConfirmAsync(Guid userId, Guid sessionApplicationId, UserRegistrationConfirmRequest request,
        byte[]? passwordHash, byte[]? passwordSalt, CancellationToken ct) =>
        QueryAsync("CONFIRM", userId, sessionApplicationId, new { request.OperationId, request.ConversationId, request.ViewId,
            ExpectedRevision = request.Revision, PasswordHash = passwordHash, PasswordSalt = passwordSalt }, ct);

    public async Task<IReadOnlyList<UserRegistrationRole>> RolesAsync(Guid userId, Guid sessionApplicationId, Guid applicationId, CancellationToken ct)
    {
        await using var db = CreateConnection();
        var rows = (await db.QueryAsync<UserRegistrationRoleScreenRow>(new CommandDefinition(
            "MARVIRTUAL.Chat_UserRegistration", new { Action = "ROLES", OperatorUserId = userId,
                OperatorApplicationId = sessionApplicationId, TargetApplicationId = applicationId },
            commandType: CommandType.StoredProcedure, cancellationToken: ct))).AsList();
        return rows.GroupBy(row => new { row.RoleId, row.Name, row.Description }).Select(group =>
            new UserRegistrationRole(group.Key.RoleId, group.Key.Name, group.Key.Description,
                group.Where(row => row.ScreenId.HasValue).Select(row => new UserRegistrationScreen(
                    row.ScreenId!.Value, row.ScreenCode!, row.ScreenTitle, row.ScreenRoute!)).ToArray())).ToArray();
    }

    private async Task<UserRegistrationOperationRow?> QueryAsync(string action, Guid userId, Guid sessionApplicationId,
        object parameters, CancellationToken ct)
    {
        var values = new DynamicParameters(parameters);
        values.Add("Action", action, DbType.AnsiString, size: 16);
        values.Add("OperatorUserId", userId, DbType.Guid);
        values.Add("OperatorApplicationId", sessionApplicationId, DbType.Guid);
        await using var db = CreateConnection();
        return await db.QuerySingleOrDefaultAsync<UserRegistrationOperationRow>(new CommandDefinition(
            "MARVIRTUAL.Chat_UserRegistration", values, commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }

    public sealed class UserRegistrationOperationRow
    {
        public Guid OperationId { get; set; }
        public Guid ConversationId { get; set; }
        public Guid ViewId { get; set; }
        public int Revision { get; set; }
        public string Status { get; set; } = "";
        public string CurrentStep { get; set; } = "";
        public string? Email { get; set; }
        public bool? ExistingUser { get; set; }
        public Guid? TargetApplicationId { get; set; }
        public string? ApplicationName { get; set; }
        public string? ApplicationCode { get; set; }
        public int? TargetRoleId { get; set; }
        public string? RoleName { get; set; }
        public string? Name { get; set; }
        public string? Phone { get; set; }
        public Guid? ResultUserId { get; set; }
        public DateTime ExpiresAtUtc { get; set; }
        public bool CanConfirm { get; set; }
        public string? ScreensJson { get; set; }
    }

    public sealed class UserRegistrationRoleScreenRow
    {
        public int RoleId { get; set; }
        public string Name { get; set; } = "";
        public string? Description { get; set; }
        public int? ScreenId { get; set; }
        public string? ScreenCode { get; set; }
        public string? ScreenTitle { get; set; }
        public string? ScreenRoute { get; set; }
    }
}
