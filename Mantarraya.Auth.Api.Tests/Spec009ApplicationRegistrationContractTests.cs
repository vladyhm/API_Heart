using System.Text.Json;
using Mantarraya.Auth.Api.Models.RagMarVirtual;

internal static class Spec009ApplicationRegistrationContractTests
{
    private static int _passed;
    private static int _failed;

    public static int Run(string apiRoot)
    {
        _passed = 0; _failed = 0;
        RequestShapeCases();
        SourceContractCases(apiRoot);
        Console.WriteLine($"SPEC009 application registration contract: {_passed} passed, {_failed} failed (source/model only; no SQL/API calls).");
        return _failed == 0 ? 0 : 1;
    }

    private static void RequestShapeCases()
    {
        var conversation = Guid.NewGuid(); var view = Guid.NewGuid(); var request = Guid.NewGuid();
        var operation = Guid.NewGuid();
        var firstName = new ApplicationRegistrationCaptureRequest(conversation, view, request, "name", "Aplicación Norte");
        Check("initial-name-shape", firstName.HasValidShape());
        Check("name-limit-reaches-SP", (firstName with { Value = new string('x', 101) }).HasValidShape());
        Check("code-update-shape", (firstName with { OperationId = operation, Revision = 1, Field = "code", Value = "NORTE" }).HasValidShape());
        Check("initial-code-rejected", !(firstName with { Field = "code" }).HasValidShape());
        Check("operation-without-revision-rejected", !(firstName with { OperationId = operation }).HasValidShape());
        Check("revision-without-operation-rejected", !(firstName with { Revision = 1 }).HasValidShape());
        Check("unknown-field-rejected", !(firstName with { Field = "Name" }).HasValidShape());
        Check("extra-field-rejected", !(firstName with { Extra = new Dictionary<string, JsonElement> { ["actor"] = JsonDocument.Parse("1").RootElement } }).HasValidShape());
    }

    private static void SourceContractCases(string apiRoot)
    {
        var sqlRoot = Path.Combine(apiRoot, "DataBase", "RAG-MarVirtual", "SPEC009");
        var appSql = File.ReadAllText(Path.Combine(sqlRoot, "002_ApplicationRegistration.sql"));
        var companySql = File.ReadAllText(Path.Combine(apiRoot, "DataBase", "RAG-MarVirtual", "SPEC007", "001_CompanyRegistration.sql"));
        var lifecycleSql = File.ReadAllText(Path.Combine(sqlRoot, "001_GuidedConversationLifecycle.sql"));
        var appController = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Controllers", "Rag", "RagMarVirtualApplicationRegistration.cs"));
        var lifecycleController = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Controllers", "Rag", "GuidedConversationController.cs"));
        var companyController = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Controllers", "Rag", "RagMarVirtualCompanyRegistration.cs"));
        var companyRepository = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Data", "RagMarVirtualRepository.cs"));
        var repository = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Data", "ApplicationRegistrationRepository.cs"));

        Check("application-endpoints-use-CHAT-policy", appController.Contains("[Authorize(Policy = RagMarVirtualAccessPolicy.Name)]", StringComparison.Ordinal));
        Check("lifecycle-endpoints-use-CHAT-policy", lifecycleController.Contains("[Authorize(Policy = RagMarVirtualAccessPolicy.Name)]", StringComparison.Ordinal));
        Check("repository-calls-only-SP-for-application", repository.Contains("MARVIRTUAL.Chat_ApplicationRegistration", StringComparison.Ordinal) && !repository.Contains("INSERT security.Applications", StringComparison.Ordinal));
        var captureStart = appSql.IndexOf("IF @Action='CAPTURE'", StringComparison.Ordinal);
        var captureEnd = appSql.IndexOf("IF @Action='STATUS' OR @Action='CONFIRM'", captureStart, StringComparison.Ordinal);
        Check("capture-branch-is-present", captureStart >= 0 && captureEnd > captureStart);
        if (captureStart >= 0 && captureEnd > captureStart)
        {
            var capture = appSql[captureStart..captureEnd];
            Check("capture-validates-format-length", capture.Contains("FIELD_REQUIRED", StringComparison.Ordinal) && capture.Contains("FIELD_TOO_LONG", StringComparison.Ordinal));
            Check("capture-preserves-exact-accepted-value", capture.Contains("@Normalized NVARCHAR(MAX)=@Value", StringComparison.Ordinal));
            Check("capture-does-not-query-duplicate-catalog", !capture.Contains("security.Applications", StringComparison.Ordinal));
            Check("capture-persists-proposal-before-summary", capture.Contains("INSERT MARVIRTUAL.ApplicationRegistrationOperations", StringComparison.Ordinal) && capture.Contains("State=@State", StringComparison.Ordinal));
        }
        var createStart = appSql.IndexOf("CREATE OR ALTER PROCEDURE security.Application_Create", StringComparison.Ordinal);
        var registrationStart = appSql.IndexOf("CREATE OR ALTER PROCEDURE MARVIRTUAL.Chat_ApplicationRegistration", StringComparison.Ordinal);
        var create = createStart >= 0 && registrationStart > createStart ? appSql[createStart..registrationStart] : string.Empty;
        Check("final-create-checks-Code-under-transaction-and-app-lock", create.Contains("@@TRANCOUNT=0", StringComparison.Ordinal) && create.Contains("sp_getapplock", StringComparison.Ordinal) && create.Contains("UPDLOCK,HOLDLOCK", StringComparison.Ordinal));
        Check("catalog-retains-real-unique-Code-constraint", appSql.Contains("WHERE Code=@Code", StringComparison.Ordinal) && appSql.Contains("INSERT security.Applications(Code,Name)", StringComparison.Ordinal));
        var confirmStart = appSql.IndexOf("IF @Action='STATUS' OR @Action='CONFIRM'", StringComparison.Ordinal);
        var snapshotStart = appSql.IndexOf("ReturnSnapshot:", confirmStart, StringComparison.Ordinal);
        if (confirmStart >= 0 && snapshotStart > confirmStart)
        {
            var confirm = appSql[confirmStart..snapshotStart];
            Check("duplicate-409-state-preserves-Code-for-edit", confirm.Contains("SET @CodeError='CODE_ALREADY_EXISTS'", StringComparison.Ordinal) && !confirm.Contains("SET Code=NULL", StringComparison.Ordinal));
            Check("save-commits-once-and-persists-success-chat-turn", confirm.Contains("State='COMMITTED'", StringComparison.Ordinal) && confirm.Contains("INSERT MARVIRTUAL.ChatMessages", StringComparison.Ordinal));
            Check("unique-key-race-refreshes-persisted-proposal", appController.Contains("ex.Number is 51909 or 2601 or 2627", StringComparison.Ordinal));
        }
        Check("lifecycle-cancel-replays-after-lock", lifecycleSql.Contains("FaroGuidedCancel:", StringComparison.Ordinal) && lifecycleSql.IndexOf("WITH(UPDLOCK,HOLDLOCK)\n      WHERE OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId AND CancelRequestId=@CancelRequestId", StringComparison.Ordinal) > lifecycleSql.IndexOf("IF @CancelLock<0", StringComparison.Ordinal));
        Check("cancel-clears-discarded-proposal-values", lifecycleSql.Contains("State='CANCELLED',Name=NULL,Code=NULL", StringComparison.Ordinal));
        Check("temporary-delete-requires-open-server-marker", lifecycleSql.Contains("IF @MarkerState='OPEN'", StringComparison.Ordinal) && lifecycleSql.Contains("DELETE MARVIRTUAL.ChatConversations WHERE ConversationId=@ConversationId AND OwnerUserId=@OperatorUserId AND OwnerApplicationId=@OperatorApplicationId", StringComparison.Ordinal));
        Check("open-replay-returns-existing-marker-without-duplicate-insert", lifecycleSql.Contains("IF @OpenedConversation IS NOT NULL", StringComparison.Ordinal) && lifecycleSql.Contains("SET @Replayed=1", StringComparison.Ordinal) && lifecycleSql.Contains("@CommandMessageId AS CommandMessageId", StringComparison.Ordinal));
        Check("open-replay-rejects-cancelled-marker", lifecycleSql.Contains("IF @OpenState='CANCELLED' THROW 51706", StringComparison.Ordinal));
        Check("open-response-includes-guided-panel-state-and-message-identities", lifecycleSql.Contains("@GuidedFlowId AS GuidedFlowId", StringComparison.Ordinal) && lifecycleSql.Contains("@ActiveStep AS ActiveStep", StringComparison.Ordinal) && lifecycleSql.Contains("@ViewId AS ViewId", StringComparison.Ordinal) && lifecycleSql.Contains("@QuestionMessageId AS QuestionMessageId", StringComparison.Ordinal));
        Check("application-expiry-is-inclusive-and-uses-injected-utc-clock", lifecycleSql.Contains("ExpiresAtUtc<=@NowUtc", StringComparison.Ordinal) && appSql.Contains("ExpiresAtUtc<=@NowUtc", StringComparison.Ordinal) && repository.Contains("NowUtc = _timeProvider.GetUtcNow().UtcDateTime", StringComparison.Ordinal));
        Check("company-expiry-uses-same-24-hour-marker-and-operation-clock", lifecycleSql.Contains("FlowKind IN('APPLICATION_REGISTRATION','COMPANY_REGISTRATION')", StringComparison.Ordinal) && companySql.Contains("DATEADD(HOUR,24,@Now)", StringComparison.Ordinal) && companySql.Contains("ExpiresAtUtc<=@NowUtc", StringComparison.Ordinal) && companyRepository.Contains("p.Add(\"NowUtc\", _timeProvider.GetUtcNow().UtcDateTime", StringComparison.Ordinal));
        Check("both-flowKinds-expire-and-explicit-cancel-deletes-only-temporaries", lifecycleSql.Contains("@MarkerState='OPEN' OR (@MarkerFlow IN('APPLICATION_REGISTRATION','COMPANY_REGISTRATION') AND @MarkerState='EXPIRED')", StringComparison.Ordinal) && lifecycleSql.Contains("DELETE MARVIRTUAL.CompanyRegistrationViews", StringComparison.Ordinal) && lifecycleSql.Contains("DELETE MARVIRTUAL.ApplicationRegistrationViews", StringComparison.Ordinal));
        Check("company-expiry-returns-stable-409", companyController.Contains("FLOW_EXPIRED", StringComparison.Ordinal) && companyController.Contains("51706 => Conflict(new RagChatApiError(\"FLOW_EXPIRED\"", StringComparison.Ordinal));
        Check("company-open-creates-and-reuses-guided-view", lifecycleSql.Contains("INSERT MARVIRTUAL.CompanyRegistrationViews", StringComparison.Ordinal) && companySql.Contains("IF @ViewId IS NULL AND @GuidedState IS NOT NULL", StringComparison.Ordinal) && companySql.Contains("OR EXISTS(SELECT 1 FROM MARVIRTUAL.GuidedConversationLifecycle g", StringComparison.Ordinal));
        Check("company-confirm-commits-lifecycle-marker", companySql.Contains("UPDATE MARVIRTUAL.GuidedConversationLifecycle SET State='COMMITTED'", StringComparison.Ordinal));
        Check("company-temporary-expiry-and-operation-share-deadline", companySql.Contains("ExpiresAtUtc=COALESCE(g.ExpiresAtUtc,DATEADD(HOUR,24,o.CreatedAtUtc))", StringComparison.Ordinal) && companySql.Contains("COALESCE(@GuidedExpiresAtUtc,DATEADD(HOUR,24,@Now))", StringComparison.Ordinal));
        Check("confirm-serialization-conflict-is-operation-unknown", appController.Contains("action == \"CONFIRM\" && (ex.Number is 51703 or 1205 or 1222)", StringComparison.Ordinal) && appController.Contains("\"OPERATION_UNKNOWN\"", StringComparison.Ordinal));
        var terminalStatus = appSql.IndexOf("IF @Action='STATUS' AND EXISTS", confirmStart, StringComparison.Ordinal);
        var missingView = appSql.IndexOf("IF NOT EXISTS(SELECT 1 FROM MARVIRTUAL.ApplicationRegistrationViews", confirmStart, StringComparison.Ordinal);
        Check("status-recovers-deleted-cancelled-temporary-via-tombstone", terminalStatus > confirmStart && terminalStatus < missingView && appSql.Contains("c.ResultState IN('CANCELLED_AND_DELETED','CANCELLED_PRESERVED')", StringComparison.Ordinal) && appSql.Contains("SET @State='CANCELLED'", StringComparison.Ordinal));
        Check("cancel-after-commit-returns-already-committed", lifecycleSql.Contains("IF @MarkerState='COMMITTED'", StringComparison.Ordinal) && lifecycleSql.Contains("SELECT CAST('ALREADY_COMMITTED'", StringComparison.Ordinal) && lifecycleController.Contains("row.State == \"ALREADY_COMMITTED\"", StringComparison.Ordinal));
        Check("cancel-deadlock-replays-same-key", lifecycleController.Contains("ex.Number == 1205", StringComparison.Ordinal) && lifecycleController.Contains("request.CancelRequestId, ct)", StringComparison.Ordinal));
        Check("company-confirm-deadlock-is-operation-unknown", companyController.Contains("action == \"CONFIRM\"", StringComparison.Ordinal) && companyController.Contains("OPERATION_UNKNOWN", StringComparison.Ordinal));
        Check("unsupported-flow-is-422", lifecycleController.Contains("UnprocessableEntity(new RagChatApiError(\"UNSUPPORTED_FLOW\"", StringComparison.Ordinal) && lifecycleSql.Contains("THROW 51708,'UNSUPPORTED_FLOW'", StringComparison.Ordinal));
        var tombstoneTable = lifecycleSql.IndexOf("CREATE TABLE MARVIRTUAL.GuidedConversationCancellations", StringComparison.Ordinal);
        var tombstoneInsert = lifecycleSql.IndexOf("INSERT MARVIRTUAL.GuidedConversationCancellations(OperatorUserId,OperatorApplicationId,CancelRequestId,ConversationId,OperationId,ResultState)", StringComparison.Ordinal);
        var appStatusAt = appSql.IndexOf("IF @Action='STATUS' AND EXISTS", confirmStart, StringComparison.Ordinal);
        var appViewAt = appSql.IndexOf("SELECT @Current=IsCurrent", appStatusAt, StringComparison.Ordinal);
        Check("tombstone-operation-id-is-nullable-and-upgrade-idempotent", tombstoneTable >= 0 && lifecycleSql.Contains("OperationId UNIQUEIDENTIFIER NULL", StringComparison.Ordinal) && lifecycleSql.Contains("COL_LENGTH(N'MARVIRTUAL.GuidedConversationCancellations',N'OperationId') IS NULL", StringComparison.Ordinal));
        Check("cancel-persists-active-operation-before-delete", lifecycleSql.Contains("@ActiveOperationId UNIQUEIDENTIFIER", StringComparison.Ordinal) && lifecycleSql.Contains("@ActiveOperationId=o.OperationId", StringComparison.Ordinal) && lifecycleSql.Contains("VALUES(@OperatorUserId,@OperatorApplicationId,@CancelRequestId,@ConversationId,@ActiveOperationId,@Result)", StringComparison.Ordinal) && lifecycleSql.IndexOf("@ActiveOperationId=o.OperationId", StringComparison.Ordinal) < lifecycleSql.IndexOf("DELETE MARVIRTUAL.ChatConversations", StringComparison.Ordinal));
        Check("application-status-matches-operation-owner-app-flow-and-tombstone", appStatusAt > confirmStart && appStatusAt < appViewAt && appSql.Contains("c.OperationId=@OperationId", StringComparison.Ordinal) && appSql.Contains("l.FlowKind='APPLICATION_REGISTRATION'", StringComparison.Ordinal) && appSql.Contains("l.OperatorUserId=@OperatorUserId", StringComparison.Ordinal) && appSql.Contains("l.OperatorApplicationId=@OperatorApplicationId", StringComparison.Ordinal) && appSql.Contains("THROW 51704,'FLOW_NOT_FOUND',1", StringComparison.Ordinal));
        var companyStatusAt = companySql.IndexOf("IF @Action='STATUS' OR @Action='CONFIRM' OR @Action='REJECT' OR @Action='RECONCILE_HISTORY'", StringComparison.Ordinal);
        var companyTombstoneAt = companySql.IndexOf("IF @Action='STATUS' AND EXISTS", companyStatusAt, StringComparison.Ordinal);
        var companyViewAt = companySql.IndexOf("SELECT @Current=v.IsCurrent", companyTombstoneAt, StringComparison.Ordinal);
        Check("company-status-searches-tombstone-before-view", companyStatusAt >= 0 && companyTombstoneAt > companyStatusAt && companyTombstoneAt < companyViewAt && companySql.Contains("@Action<>'STATUS' AND @ViewId IS NULL", StringComparison.Ordinal));
        Check("company-status-matches-operation-owner-app-flow-and-tombstone", companySql.Contains("c.OperationId=@OperationId", StringComparison.Ordinal) && companySql.Contains("l.FlowKind='COMPANY_REGISTRATION'", StringComparison.Ordinal) && companySql.Contains("l.OperatorUserId=@OperatorUserId", StringComparison.Ordinal) && companySql.Contains("l.OperatorApplicationId=@OperatorApplicationId", StringComparison.Ordinal) && companySql.Contains("THROW 51704,'FLOW_NOT_FOUND',1", StringComparison.Ordinal));
        Check("company-status-51704-maps-to-flow-not-found", companyController.Contains("MapCompanyRegistrationSqlError(ex, action)", StringComparison.Ordinal) && companyController.Contains("51704 when action == \"STATUS\" => NotFound(new RagChatApiError(\"FLOW_NOT_FOUND\"", StringComparison.Ordinal));
    }

    private static void Check(string name, bool condition)
    {
        if (condition) { _passed++; return; }
        _failed++; Console.Error.WriteLine($"FAIL {name}");
    }
}
