using System.Reflection;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

internal static class Spec012UserRegistrationContractTests
{
    private static int _passed;
    private static int _failed;

    internal static int Run(string apiRoot)
    {
        _passed = 0; _failed = 0;
        ShapeAndValidation();
        EndpointPolicy();
        SourceContract(apiRoot);
        Console.WriteLine($"SPEC012 user registration contract: {_passed} passed, {_failed} failed (contract/source only; no DEV writes).");
        return _failed == 0 ? 0 : 1;
    }

    private static void ShapeAndValidation()
    {
        Check("valid email accepted", UserRegistrationRequestValidator.ValidEmail("qa@example.invalid"));
        Check("malformed email rejected", !UserRegistrationRequestValidator.ValidEmail("not-an-email"));
        Check("email over DB limit rejected", !UserRegistrationRequestValidator.ValidEmail(new string('a', 245) + "@example.invalid"));
        Check("operator identity absent from request models", typeof(UserRegistrationCaptureRequest).GetProperty("UserId") is null && typeof(UserRegistrationConfirmRequest).GetProperty("OperatorUserId") is null);
        Check("password exists only on confirm transport", typeof(UserRegistrationConfirmRequest).GetProperty("Password") is not null && typeof(UserRegistrationCaptureRequest).GetProperty("Password") is null);
        Check("oversize email is classified by the email validator", UserRegistrationRequestValidator.ValidEmail(new string('a', 241) + "@example.invalid") == false);
    }

    private static void EndpointPolicy()
    {
        var type = typeof(RagMarVirtualUserRegistrationController);
        Check("versioned route", type.GetCustomAttribute<RouteAttribute>()?.Template == "api/RAG-MarVirtual/user-registration/v1");
        Check("Faro admin policy", type.GetCustomAttribute<AuthorizeAttribute>()?.Policy == Mantarraya.Auth.Api.Services.RagMarVirtualAccessPolicy.Name);
        foreach (var method in new[] { "Open", "Capture", "Roles", "View", "Confirm", "Status", "Cancel" })
            Check($"{method} POST", type.GetMethod(method)?.GetCustomAttribute<HttpPostAttribute>() is not null);
    }

    private static void SourceContract(string apiRoot)
    {
        var controller = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Controllers", "Rag", "RagMarVirtualUserRegistrationController.cs"));
        var repository = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Data", "UserRegistrationRepository.cs"));
        var program = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Program.cs"));
        var sql = File.ReadAllText(Path.Combine(apiRoot, "DataBase", "RAG-MarVirtual", "SPEC012", "001_UserRegistration.sql"));
        var operationTable = sql[..sql.IndexOf("CREATE OR ALTER PROCEDURE", StringComparison.Ordinal)];
        Check("controller hashes server-side and clears request password", controller.Contains("passwordHasher.HashPassword(password)", StringComparison.Ordinal) && controller.Contains("request.Password = null", StringComparison.Ordinal));
        var emailLengthError = controller.IndexOf("request.Field == \"EMAIL\" && (request.Value?.Length > 256", StringComparison.Ordinal);
        var generalLengthGuard = controller.IndexOf("if (request.Value?.Length > 256) return InvalidRequest()", StringComparison.Ordinal);
        Check("oversize email receives a specific INVALID_EMAIL response before generic length guard", emailLengthError >= 0 && generalLengthGuard > emailLengthError && controller.IndexOf("hasta 256 caracteres", emailLengthError, StringComparison.Ordinal) > emailLengthError);
        Check("confirm replay returns committed result before password requirement", controller.IndexOf("current.Status is \"COMMITTED\"", StringComparison.Ordinal) < controller.IndexOf("passwordHasher.HashPassword(password)", StringComparison.Ordinal));
        Check("repository uses the dedicated parameterized SP", repository.Contains("MARVIRTUAL.Chat_UserRegistration", StringComparison.Ordinal) && repository.Contains("CommandType.StoredProcedure", StringComparison.Ordinal));
        Check("repository registered", program.Contains("AddScoped<UserRegistrationRepository>()", StringComparison.Ordinal));
        Check("SP validates active app, same-app role, active screens", sql.Contains("FROM security.Applications", StringComparison.Ordinal) && sql.Contains("r.ApplicationId=@TargetApplicationId", StringComparison.Ordinal) && sql.Contains("s.ApplicationId=@TargetApplicationId AND s.IsActive=1", StringComparison.Ordinal));
        Check("new-user transaction sets email activation and sales status", sql.Contains("EmailActivated,EmailActivatedAt,SalesActivationStatus", StringComparison.Ordinal) && sql.Contains("@EmailCurrent,@EmailCurrent,@NameCurrent,@PhoneCurrent,NULL,@PasswordHash,@PasswordSalt,1,0,1,@Now,1,0,0", StringComparison.Ordinal));
        Check("operation storage does not include password/hash/salt", !operationTable.Contains("Password", StringComparison.OrdinalIgnoreCase));
        Check("commit clears temporary profile fields", sql.Contains("Status='COMMITTED',CurrentStep='DONE',ResultUserId=@UserId,", StringComparison.Ordinal) && sql.Contains("Email=NULL,ExistingUser=NULL,TargetApplicationId=NULL,TargetRoleId=NULL,Name=NULL,Phone=NULL", StringComparison.Ordinal));
        Check("confirm requires REVIEW", sql.Contains("CurrentStep<>'REVIEW'", StringComparison.Ordinal));
    }

    private static void Check(string name, bool condition)
    {
        if (condition) { _passed++; return; }
        _failed++; Console.Error.WriteLine($"FAIL {name}");
    }
}
