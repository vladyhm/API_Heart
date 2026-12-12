using System.Text.Json;
using System.Data;
using Dapper;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public sealed class RagMarVirtualRepository
{
    private readonly string _connectionString;
    private readonly TimeProvider _timeProvider;
    public RagMarVirtualRepository(IConfiguration configuration, TimeProvider? timeProvider = null)
    {
        _connectionString = configuration["Sql:ConnectionString"] ?? configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Missing SQL configuration for RAG-MarVirtual.");
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    private SqlConnection CreateConnection() => new(_connectionString);

    public async Task AssertFaroAdminAsync(Guid userId, Guid applicationId, CancellationToken ct)
    {
        await using var db = CreateConnection(); await db.OpenAsync(ct);
        await db.ExecuteAsync(new CommandDefinition("MARVIRTUAL.Chat_AssertFaroAdmin", new { OperatorUserId=userId, OperatorApplicationId=applicationId }, commandType:CommandType.StoredProcedure, cancellationToken:ct));
    }

    public async Task<IReadOnlyList<RagExplorerRow>> ListEntitiesAsync(Guid userId, Guid appId, RagChatEntityType entityType, CancellationToken ct)
    {
        if (!Enum.IsDefined(entityType)) throw new ArgumentOutOfRangeException(nameof(entityType));
        await using var db = CreateConnection(); await db.OpenAsync(ct);
        var rows = await db.QueryAsync<RagExplorerRow>(new CommandDefinition("MARVIRTUAL.Chat_ListEntities",
            new { OperatorUserId = userId, OperatorApplicationId = appId, EntityType = entityType.ToString() },
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
        return rows.AsList();
    }

    public async Task<IReadOnlyList<RagExplorerRow>> ExploreAsync(Guid userId, Guid appId, RagChatIntent intent, CancellationToken ct)
    {
        await using var db=CreateConnection(); await db.OpenAsync(ct);
        var rows=await db.QueryAsync<RagExplorerRow>(new CommandDefinition("MARVIRTUAL.Chat_ExploreAccess", BuildExploreParameters(userId, appId, intent), commandType:CommandType.StoredProcedure, cancellationToken:ct));
        return rows.AsList();
    }

    private static object BuildExploreParameters(Guid userId, Guid appId, RagChatIntent intent) => new
    {
        OperatorUserId = userId,
        OperatorApplicationId = appId,
        intent.RelationCode,
        intent.DirectionCode,
        SubjectQuery = intent.SubjectQuery,
        intent.CompanyQuery,
        intent.ApplicationQuery
    };

    public async Task<RagChatContext?> GetContextAsync(Guid userId, Guid appId, Guid conversationId, CancellationToken ct)
    {
        await using var db=CreateConnection(); await db.OpenAsync(ct);
        return await db.QuerySingleOrDefaultAsync<RagChatContext>(new CommandDefinition("MARVIRTUAL.Chat_ContextGet", new { OperatorUserId=userId, OperatorApplicationId=appId, ConversationId=conversationId }, commandType:CommandType.StoredProcedure, cancellationToken:ct));
    }

    public async Task SaveContextAsync(Guid userId, Guid appId, Guid conversationId, RagChatIntent? intent, DateTime expiresAtUtc, CancellationToken ct)
    {
        await using var db=CreateConnection(); await db.OpenAsync(ct);
        await db.ExecuteAsync(new CommandDefinition("MARVIRTUAL.Chat_ContextSave", new { OperatorUserId=userId, OperatorApplicationId=appId, ConversationId=conversationId, intent?.RelationCode, intent?.DirectionCode, intent?.SubjectQuery, intent?.CompanyQuery, intent?.ApplicationQuery, ListEntityOnly = intent?.ListEntityOnly ?? false, ExpiresAtUtc=expiresAtUtc }, commandType:CommandType.StoredProcedure, cancellationToken:ct));
    }

    public async Task ClearContextAsync(Guid userId, Guid appId, CancellationToken ct)
    {
        await using var db=CreateConnection(); await db.OpenAsync(ct);
        await db.ExecuteAsync(new CommandDefinition("MARVIRTUAL.Chat_ContextClear", new { OperatorUserId=userId, OperatorApplicationId=appId }, commandType:CommandType.StoredProcedure, cancellationToken:ct));
    }

    public async Task<IReadOnlyList<RagChatConversation>> ListConversationsAsync(Guid userId, Guid appId, CancellationToken ct)
    {
        await using var db=CreateConnection(); var rows=await db.QueryAsync<RagChatConversation>(new CommandDefinition("MARVIRTUAL.Chat_ListConversations", new { OperatorUserId=userId, OperatorApplicationId=appId }, commandType:CommandType.StoredProcedure, cancellationToken:ct)); return rows.AsList();
    }
    public async Task<RagChatConversationDetail?> GetConversationAsync(Guid userId, Guid appId, Guid id, CancellationToken ct)
    {
        await using var db=CreateConnection(); using var result=await db.QueryMultipleAsync(new CommandDefinition("MARVIRTUAL.Chat_GetConversation", new { OperatorUserId=userId, OperatorApplicationId=appId, ConversationId=id, IncludePresentation=true }, commandType:CommandType.StoredProcedure, cancellationToken:ct)); var conversation=await result.ReadSingleOrDefaultAsync<RagChatConversation>(); var messages=(await result.ReadAsync<StoredMessage>()).Select(m => new RagChatMessage(m.Role, m.Content, m.Intent, m.CreatedAt, m.PresentationJson is null ? null : JsonSerializer.Deserialize<RagChatPresentation>(m.PresentationJson))).ToArray(); return conversation is null?null:new(conversation,messages);
    }
    public async Task<Guid> SaveConversationTurnAsync(Guid userId, Guid appId, Guid? id, string question, string answer, string? intent, CancellationToken ct, RagChatPresentation? presentation = null)
    {
        await using var db=CreateConnection(); return await db.QuerySingleAsync<Guid>(new CommandDefinition("MARVIRTUAL.Chat_SaveConversationTurn", new { OperatorUserId=userId, OperatorApplicationId=appId, ConversationId=id, Question=question, Answer=answer, Intent=intent, PresentationJson=presentation is null ? null : JsonSerializer.Serialize(presentation) }, commandType:CommandType.StoredProcedure, cancellationToken:ct));
    }

    public async Task<CompanyRegistrationSnapshotRow> CompanyRegistrationAsync(
        string action, Guid userId, Guid appId, Guid? conversationId, Guid? clientViewNonce,
        Guid? clientRequestId, Guid? viewId, Guid? operationId, int? revision,
        bool hasCode, string? code, bool hasName, string? name,
        string? question, string? answer, string? presentationJson, CancellationToken ct)
    {
        await using var db = CreateConnection();
        await db.OpenAsync(ct);
        await db.ExecuteAsync(new CommandDefinition("""
            SET ANSI_NULLS ON;
            SET QUOTED_IDENTIFIER ON;
            SET ANSI_PADDING ON;
            SET ANSI_WARNINGS ON;
            SET ARITHABORT ON;
            SET CONCAT_NULL_YIELDS_NULL ON;
            SET NUMERIC_ROUNDABORT OFF;
            SET NOCOUNT ON;
            """, cancellationToken: ct));

        var p = new DynamicParameters();
        p.Add("Action", action, DbType.AnsiString, size: 24);
        p.Add("OperatorUserId", userId, DbType.Guid);
        p.Add("OperatorApplicationId", appId, DbType.Guid);
        p.Add("ConversationId", conversationId, DbType.Guid);
        p.Add("ClientViewNonce", clientViewNonce, DbType.Guid);
        p.Add("ClientRequestId", clientRequestId, DbType.Guid);
        p.Add("ViewId", viewId, DbType.Guid);
        p.Add("OperationId", operationId, DbType.Guid);
        p.Add("Revision", revision, DbType.Int32);
        p.Add("HasCode", hasCode, DbType.Boolean);
        p.Add("Code", code, DbType.String, size: -1);
        p.Add("HasName", hasName, DbType.Boolean);
        p.Add("Name", name, DbType.String, size: -1);
        p.Add("Question", question, DbType.String, size: 2000);
        p.Add("Answer", answer, DbType.String, size: -1);
        p.Add("Intent", "company_registration", DbType.AnsiString, size: 32);
        p.Add("PresentationJson", presentationJson, DbType.String, size: -1);
        p.Add("NowUtc", _timeProvider.GetUtcNow().UtcDateTime, DbType.DateTime2);
        return await db.QuerySingleAsync<CompanyRegistrationSnapshotRow>(new CommandDefinition(
            "MARVIRTUAL.Chat_CompanyRegistration", p, commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }

    public sealed class CompanyRegistrationSnapshotRow
    {
        public Guid? ConversationId { get; set; }
        public Guid? ViewId { get; set; }
        public Guid? OperationId { get; set; }
        public int? Revision { get; set; }
        public string? State { get; set; }
        public string? Code { get; set; }
        public string? Name { get; set; }
        public string? CodeErrorCode { get; set; }
        public string? NameErrorCode { get; set; }
        public DateTime? ExpiresAtUtc { get; set; }
        public Guid? CompanyId { get; set; }
        public string? ResultCode { get; set; }
        public string? ResultName { get; set; }
        public bool Replayed { get; set; }
        public bool? IsCurrent { get; set; }
    }

    private sealed record StoredMessage(string Role, string Content, string? Intent, DateTime CreatedAt, string? PresentationJson);
}


