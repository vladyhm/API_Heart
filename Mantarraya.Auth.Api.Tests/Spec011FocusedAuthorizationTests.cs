using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

internal static class Spec011FocusedAuthorizationTests
{
    private const string FaroApplicationId = "B412433E-F36B-1410-89C1-007ABD9C3A9B";
    private static readonly byte[] Key = Encoding.UTF8.GetBytes("spec011-focused-auth-test-key-at-least-32-bytes");

    public static async Task<int> RunAsync(string apiRoot)
    {
        try
        {
            VerifyApplicationEligibilitySource(apiRoot);
            await VerifyNegativeIdentityIsRejectedByMiddleware();
            Console.WriteLine("SPEC011 focused authorization: PASS source-contract=3 HTTP=403-empty-body repository-not-called");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SPEC011 focused authorization: FAIL {ex.GetType().Name}");
            return 1;
        }
    }

    private static void VerifyApplicationEligibilitySource(string apiRoot)
    {
        var sql = File.ReadAllText(Path.Combine(apiRoot, "DataBase", "RAG-MarVirtual", "SPEC011", "001_RoleRegistration.sql"));
        var controller = File.ReadAllText(Path.Combine(apiRoot, "Mantarraya.Auth.Api", "Controllers", "Rag", "RagMarVirtualRoleRegistrationController.cs"));
        Require(sql.Contains("IF @SelectedApplicationId IS NULL OR NOT EXISTS(SELECT 1 FROM security.Applications WHERE Id=@SelectedApplicationId AND IsActive=1)", StringComparison.Ordinal), "capture-application-exists-and-active-guard");
        Require(sql.Contains("IF NOT EXISTS(SELECT 1 FROM security.Applications WITH(UPDLOCK,HOLDLOCK) WHERE Id=@AppId AND IsActive=1)", StringComparison.Ordinal), "confirm-rechecks-application-active-under-lock");
        Require(controller.Contains("51106 => NotFound(new RoleRegistrationApiError(\"APPLICATION_NOT_ELIGIBLE\"", StringComparison.Ordinal), "ineligible-application-maps-to-generic-404-code");
    }

    private static async Task VerifyNegativeIdentityIsRejectedByMiddleware()
    {
        var repositoryResolved = false;
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(RagMarVirtualRoleRegistrationController).Assembly).AddControllersAsServices();
        builder.Services.AddSingleton<RoleRegistrationRepository>(_ =>
        {
            repositoryResolved = true;
            throw new InvalidOperationException("REPOSITORY_MUST_NOT_BE_RESOLVED");
        });
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options => options.TokenValidationParameters = new()
        {
            ValidIssuer = "spec011-local", ValidAudience = "spec011-local", IssuerSigningKey = new SymmetricSecurityKey(Key),
            ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true, ValidateIssuerSigningKey = true
        });
        builder.Services.AddAuthorization(RagMarVirtualAccessPolicy.Configure);
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            client.DefaultRequestHeaders.Authorization = new("Bearer", CreateOperatorToken());
            using var response = await client.PostAsync("/api/RAG-MarVirtual/role-registration/v1/open",
                new StringContent("{\"creationRequestId\":\"11111111-1111-4111-8111-111111111111\"}", Encoding.UTF8, "application/json"));
            var body = await response.Content.ReadAsStringAsync();
            Require((int)response.StatusCode == 403, "authenticated-non-admin-http-403");
            Require(body.Length == 0, "policy-forbid-default-empty-body");
            Require(!repositoryResolved, "policy-denial-does-not-resolve-or-call-repository");
        }
        finally { await app.StopAsync(); }
    }

    private static string CreateOperatorToken()
    {
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, "11111111-1111-4111-8111-111111111112"),
            new Claim("applicationId", FaroApplicationId),
            new Claim("applicationCode", "ELFARO"),
            new Claim(ClaimTypes.Role, "OPERATOR")
        };
        var token = new JwtSecurityToken("spec011-local", "spec011-local", claims, expires: DateTime.UtcNow.AddMinutes(2),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Key), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static void Require(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("ASSERT_" + name);
    }
}