using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public sealed class ApplicationRegistrationRepository
{
    private readonly string _connectionString;
    private readonly TimeProvider _timeProvider;

    public ApplicationRegistrationRepository(IConfiguration configuration, TimeProvider timeProvider)
    {
        _connectionString = configuration["Sql:ConnectionString"] ?? configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Missing SQL configuration for application registration.");
        _timeProvider = timeProvider;
    }

    private SqlConnection CreateConnection() => new(_connectionString);

    public async Task<ApplicationRegistrationSnapshotRow> ExecuteAsync(
        string action, Guid userId, Guid applicationId, Guid? conversationId, Guid? clientViewNonce,
        Guid? clientRequestId, Guid? viewId, Guid? operationId, int? revision, string? field,
        string? value, CancellationToken ct)
    {
        await using var db = CreateConnection();
        await db.OpenAsync(ct);
        return await db.QuerySingleAsync<ApplicationRegistrationSnapshotRow>(new CommandDefinition(
            "MARVIRTUAL.Chat_ApplicationRegistration",
            new { Action = action, OperatorUserId = userId, OperatorApplicationId = applicationId,
                ConversationId = conversationId, ClientViewNonce = clientViewNonce, ClientRequestId = clientRequestId,
                ViewId = viewId, OperationId = operationId, Revision = revision, Field = field, Value = value, NowUtc = _timeProvider.GetUtcNow().UtcDateTime },
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }

    public async Task<GuidedConversationOpenRow> OpenGuidedConversationAsync(
        Guid userId, Guid applicationId, string flowKind, Guid creationRequestId, CancellationToken ct)
    {
        await using var db = CreateConnection();
        return await db.QuerySingleAsync<GuidedConversationOpenRow>(new CommandDefinition(
            "MARVIRTUAL.Chat_GuidedConversationLifecycle",
            new { Action = "OPEN", OperatorUserId = userId, OperatorApplicationId = applicationId,
                FlowKind = flowKind, CreationRequestId = creationRequestId, NowUtc = _timeProvider.GetUtcNow().UtcDateTime },
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }

    public async Task<GuidedConversationCancelRow> CancelGuidedConversationAsync(
        Guid userId, Guid applicationId, Guid conversationId, Guid cancelRequestId, CancellationToken ct)
    {
        await using var db = CreateConnection();
        return await db.QuerySingleAsync<GuidedConversationCancelRow>(new CommandDefinition(
            "MARVIRTUAL.Chat_GuidedConversationLifecycle",
            new { Action = "CANCEL", OperatorUserId = userId, OperatorApplicationId = applicationId,
                ConversationId = conversationId, CancelRequestId = cancelRequestId, NowUtc = _timeProvider.GetUtcNow().UtcDateTime },
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }

    public sealed class ApplicationRegistrationSnapshotRow
    {
        public Guid? ConversationId { get; set; }
        public Guid? ViewId { get; set; }
        public Guid? OperationId { get; set; }
        public int? Revision { get; set; }
        public string? State { get; set; }
        public string? Name { get; set; }
        public string? Code { get; set; }
        public Guid? ResultApplicationId { get; set; }
        public string? NameErrorCode { get; set; }
        public string? CodeErrorCode { get; set; }
        public bool IsCurrent { get; set; }
        public bool Replayed { get; set; }
    }

    public sealed class GuidedConversationOpenRow
    {
        public Guid ConversationId { get; set; }
        public Guid GuidedFlowId { get; set; }
        public Guid? ViewId { get; set; }
        public Guid? OperationId { get; set; }
        public string FlowKind { get; set; } = "";
        public string State { get; set; } = "";
        public string ActiveStep { get; set; } = "NAME";
        public int? Revision { get; set; }
        public string? ProposalState { get; set; }
        public string? Name { get; set; }
        public string? Code { get; set; }
        public long CommandMessageId { get; set; }
        public string CommandText { get; set; } = "";
        public long QuestionMessageId { get; set; }
        public string QuestionText { get; set; } = "";
        public bool CanConfirm { get; set; }
        public bool IsCurrent { get; set; }
        public bool Replayed { get; set; }
    }

    public sealed class GuidedConversationCancelRow
    {
        public string State { get; set; } = "";
        public bool Replayed { get; set; }
    }
}
