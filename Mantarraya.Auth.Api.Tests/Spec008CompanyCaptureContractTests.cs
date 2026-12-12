using System.Text.Json;
using Mantarraya.Auth.Api.Models.RagMarVirtual;

internal static class Spec008CompanyCaptureContractTests
{
    private static int _passed;
    private static int _failed;

    public static int Run(string repositoryRoot)
    {
        _passed = 0;
        _failed = 0;
        RequestShapeCases();
        CaptureErrorMappingCases();
        SourceContractCases(repositoryRoot);
        Console.WriteLine($"SPEC008 capture contract: {_passed} passed, {_failed} failed (offline; no SQL/API calls).");
        return _failed == 0 ? 0 : 1;
    }

    private static void CaptureErrorMappingCases()
    {
        var codeError = new string("FIELD_REQUIRED".ToCharArray());
        string? nameError = null;
        var legacyMappedError = codeError is "FIELD_REQUIRED" or "FIELD_TOO_LONG" || nameError is "FIELD_REQUIRED" or "FIELD_TOO_LONG"
            ? codeError is "FIELD_REQUIRED" or "FIELD_TOO_LONG" ? codeError : nameError
            : null;
        Check("synthetic-reproduces-name-capture-422-from-pending-code", legacyMappedError == "FIELD_REQUIRED");
        Check("name-capture-ignores-pending-code-error", CompanyRegistrationCaptureError.ForField("name", codeError, nameError) is null);
        Check("name-capture-keeps-name-required-error", CompanyRegistrationCaptureError.ForField("name", codeError, "FIELD_REQUIRED") == "FIELD_REQUIRED");
        Check("code-capture-keeps-code-required-error", CompanyRegistrationCaptureError.ForField("code", codeError, null) == "FIELD_REQUIRED");
        Check("unknown-capture-field-has-no-field-error", CompanyRegistrationCaptureError.ForField("other", codeError, nameError) is null);
    }

    private static void RequestShapeCases()
    {
        var conversation = Guid.NewGuid();
        var view = Guid.NewGuid();
        var nonce = Guid.NewGuid();
        var requestId = Guid.NewGuid();
        var operation = Guid.NewGuid();
        var begin = new CompanyRegistrationCaptureRequest(conversation, nonce, requestId, view, null, null, "name", "Synthetic");
        Check("begin-name-shape", begin.HasValidShape());
        Check("update-name-shape", begin with { OperationId = operation, Revision = 1 });
        Check("update-code-shape", begin with { OperationId = operation, Revision = 3, Field = "code", Value = "SYNTH" });
        Check("empty-name-reaches-server-validation", begin with { Value = "" });
        Check("oversize-name-reaches-server-validation", begin with { Value = new string('x', 101) });
        Check("begin-code-rejected", !(begin with { Field = "code" }).HasValidShape());
        Check("operation-without-revision-rejected", !(begin with { OperationId = operation }).HasValidShape());
        Check("revision-without-operation-rejected", !(begin with { Revision = 1 }).HasValidShape());
        Check("unknown-field-rejected", !(begin with { Field = "Name" }).HasValidShape());
        Check("empty-view-rejected", !(begin with { ViewId = Guid.Empty }).HasValidShape());
        Check("extra-field-rejected", !(begin with { Extra = new Dictionary<string, JsonElement> { ["actor"] = JsonDocument.Parse("1").RootElement } }).HasValidShape());
        Check("null-value-rejected", !(begin with { Value = null! }).HasValidShape());
    }

    private static void SourceContractCases(string repositoryRoot)
    {
        var sqlPath = Path.Combine(repositoryRoot, "DataBase", "RAG-MarVirtual", "SPEC007", "001_CompanyRegistration.sql");
        var controllerPath = Path.Combine(repositoryRoot, "Mantarraya.Auth.Api", "Controllers", "Rag", "RagMarVirtualCompanyRegistration.cs");
        var sql = File.ReadAllText(sqlPath);
        var controller = File.ReadAllText(controllerPath);
        var begin = sql.IndexOf("IF @Action='BEGIN_CAPTURE'", StringComparison.Ordinal);
        var next = begin < 0 ? -1 : sql.IndexOf("IF @Action='OPEN_VIEW'", begin, StringComparison.Ordinal);
        Check("begin-capture-action-allowlisted", sql.Contains("'BEGIN_CAPTURE'", StringComparison.Ordinal));
        Check("begin-capture-branch-present", begin >= 0 && next > begin);
        if (begin >= 0 && next > begin)
        {
            var branch = sql[begin..next];
            Check("begin-capture-asserts-chat-permission", sql.Contains("EXEC MARVIRTUAL.Chat_AssertFaroAdmin @OperatorUserId,@OperatorApplicationId", StringComparison.Ordinal));
            Check("begin-capture-locks-nonce", branch.Contains("sp_getapplock", StringComparison.Ordinal) && branch.Contains("FaroCompanyRegistration:Nonce:", StringComparison.Ordinal));
            Check("begin-capture-checks-conversation-owner", branch.Contains("OwnerUserId=@OperatorUserId AND OwnerApplicationId=@OperatorApplicationId", StringComparison.Ordinal));
            Check("begin-capture-replays-client-request", branch.Contains("ClientRequestId=@ClientRequestId", StringComparison.Ordinal) && branch.Contains("SET @Replayed=1", StringComparison.Ordinal));
            Check("begin-capture-writes-only-operation-state", branch.Contains("INSERT MARVIRTUAL.CompanyRegistrationOperations", StringComparison.Ordinal) && branch.Contains("UPDATE MARVIRTUAL.CompanyRegistrationOperations", StringComparison.Ordinal));
            Check("begin-capture-does-not-save-chat-turn", !branch.Contains("Chat_SaveConversationTurn", StringComparison.Ordinal));
            Check("begin-capture-does-not-create-conversation", !System.Text.RegularExpressions.Regex.IsMatch(branch, @"(?:INSERT|UPDATE)\s+MARVIRTUAL\.ChatConversations", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
            Check("begin-capture-keeps-name-syntax-validation", branch.Contains("FIELD_REQUIRED", StringComparison.Ordinal) && branch.Contains("FIELD_TOO_LONG", StringComparison.Ordinal));
            Check("begin-capture-defers-name-uniqueness", !branch.Contains("security.GeneralCompanies", StringComparison.Ordinal) && !branch.Contains("NAME_EXISTS", StringComparison.Ordinal));
        }
        var updateStart = sql.IndexOf("IF @Action='UPDATE'", StringComparison.Ordinal);
        var statusStart = updateStart < 0 ? -1 : sql.IndexOf("IF @Action='STATUS'", updateStart, StringComparison.Ordinal);
        Check("update-capture-branch-present", updateStart >= 0 && statusStart > updateStart);
        if (updateStart >= 0 && statusStart > updateStart)
        {
            var branch = sql[updateStart..statusStart];
            Check("update-capture-keeps-syntax-validation", branch.Contains("FIELD_REQUIRED", StringComparison.Ordinal) && branch.Contains("FIELD_TOO_LONG", StringComparison.Ordinal));
            Check("update-capture-defers-code-and-name-uniqueness", !branch.Contains("security.GeneralCompanies", StringComparison.Ordinal) && !branch.Contains("CODE_EXISTS", StringComparison.Ordinal) && !branch.Contains("NAME_EXISTS", StringComparison.Ordinal));
            Check("update-capture-preserves-valid-code-and-name", branch.Contains("SET @NextCode=CONVERT(NVARCHAR(50),@CodeNorm)", StringComparison.Ordinal) && branch.Contains("SET @NextName=CONVERT(NVARCHAR(100),@NameNorm)", StringComparison.Ordinal));
            Check("update-capture-ready-requires-two-valid-fields", branch.Contains("THEN 'READY' ELSE 'CAPTURING'", StringComparison.Ordinal));
        }
        var confirmStart = sql.IndexOf("IF @Action='CONFIRM'", StringComparison.Ordinal);
        var confirmEnd = confirmStart < 0 ? -1 : sql.IndexOf("ReturnSnapshot:", confirmStart, StringComparison.Ordinal);
        Check("confirm-branch-present", confirmStart >= 0 && confirmEnd > confirmStart);
        if (confirmStart >= 0 && confirmEnd > confirmStart)
        {
            var branch = sql[confirmStart..confirmEnd];
            var duplicateStart = branch.IndexOf("IF EXISTS(SELECT 1 FROM security.GeneralCompanies WHERE FaroCodeKey=@Code", StringComparison.Ordinal);
            var insertStart = branch.IndexOf("INSERT security.GeneralCompanies(Code,Name,IsActive)", StringComparison.Ordinal);
            Check("confirm-retains-transactional-uniqueness-check", branch.Contains("sp_getapplock", StringComparison.Ordinal) && duplicateStart >= 0 && insertStart > duplicateStart);
            Check("confirm-duplicate-branch-keeps-values-and-editable-state", duplicateStart >= 0 && insertStart > duplicateStart && branch[duplicateStart..insertStart].Contains("Code=@Code,Name=@Name", StringComparison.Ordinal) && branch[duplicateStart..insertStart].Contains("State=@State", StringComparison.Ordinal) && !branch[duplicateStart..insertStart].Contains("SET @Code=CASE", StringComparison.Ordinal) && !branch[duplicateStart..insertStart].Contains("SET @Name=CASE", StringComparison.Ordinal));
            Check("confirm-duplicate-path-does-not-insert", duplicateStart >= 0 && insertStart > duplicateStart && branch[duplicateStart..insertStart].Contains("GOTO ReturnSnapshot", StringComparison.Ordinal));
        }
        var endpointStart = controller.IndexOf("[HttpPost(\"company-registration/v1/capture\")]", StringComparison.Ordinal);
        var endpointEnd = endpointStart < 0 ? -1 : controller.IndexOf("[HttpPost(\"company-registration/v1/status\")]", endpointStart, StringComparison.Ordinal);
        Check("typed-capture-route-present", endpointStart >= 0 && endpointEnd > endpointStart);
        if (endpointStart >= 0 && endpointEnd > endpointStart)
        {
            var endpoint = controller[endpointStart..endpointEnd];
            Check("typed-capture-uses-begin-or-update", endpoint.Contains("\"BEGIN_CAPTURE\" : \"UPDATE\"", StringComparison.Ordinal));
            Check("typed-capture-calls-stored-procedure-repository", endpoint.Contains("CompanyRegistrationAsync", StringComparison.Ordinal));
            Check("typed-capture-checks-name-before-code", endpoint.Contains("!isBeginning && hasCode", StringComparison.Ordinal) && endpoint.Contains("current.NameErrorCode is not null", StringComparison.Ordinal));
            Check("typed-capture-maps-only-submitted-field-error", endpoint.Contains("CompanyRegistrationCaptureError.ForField(request.Field, row.CodeErrorCode, row.NameErrorCode)", StringComparison.Ordinal));
            Check("typed-capture-does-not-return-pending-other-field-required", !endpoint.Contains("row.CodeErrorCode is \"FIELD_REQUIRED\" or \"FIELD_TOO_LONG\" || row.NameErrorCode", StringComparison.Ordinal));
            Check("typed-capture-does-not-route-through-chat", !endpoint.Contains("SaveConversationTurnAsync", StringComparison.Ordinal) && !endpoint.Contains("ProcessCompanyRegistrationChat", StringComparison.Ordinal));
        }
    }

    private static void Check(string name, bool condition)
    {
        if (condition)
        {
            _passed++;
            return;
        }
        _failed++;
        Console.Error.WriteLine($"FAIL {name}");
    }

    private static void Check(string name, CompanyRegistrationCaptureRequest request) => Check(name, request.HasValidShape());
}
