using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Mantarraya.Auth.Api.Controllers;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Auth;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

internal static class GoogleAuthContractTests
{
    private static readonly Guid FaroId = Guid.Parse("B412433E-F36B-1410-89C1-007ABD9C3A9B");
    private static readonly IConfiguration Config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Auth:ApplicationId"] = "BF3272BB-B4FF-F011-8330-000D3A6CF769",
        ["Auth:Google:ClientId"] = "spec003-client-id",
        ["Jwt:Key"] = "synthetic-spec003-signing-key-at-least-32-characters",
        ["Jwt:Issuer"] = "local-test",
        ["Jwt:Audience"] = "local-test",
        ["Jwt:ExpiresMinutes"] = "5",
        ["Jwt:RefreshTokenDays"] = "5",
        ["Cors:AllowedOrigins:0"] = "http://localhost:4200"
    }).Build();

    public static void Run()
    {
        ChallengeOriginAndApplicationAreChecked();
        ChallengeIsHashedAndShortLived();
        GoogleLoginCreatesOnlyInternalSession();
        InvalidGoogleAndIneligibleMemberAreDenied();
        LegacyPasswordLoginCannotCreateFaroSession();
    }

    private static void ChallengeOriginAndApplicationAreChecked()
    {
        var repo = new Repository();
        var controller = Controller(repo, new TokenValidator(new GoogleVerifiedIdentity("google-subject", "nonce")), "https://evil.invalid");
        var badOrigin = controller.CreateGoogleLoginChallenge(new("ELFARO"), CancellationToken.None).GetAwaiter().GetResult();
        Check(badOrigin is ObjectResult { StatusCode: StatusCodes.Status403Forbidden } && repo.ChallengeCalls == 0, "Unapproved Origin must be rejected before DB writes");

        controller = Controller(repo, new TokenValidator(new GoogleVerifiedIdentity("google-subject", "nonce")), "http://localhost:4200");
        var otherApp = controller.CreateGoogleLoginChallenge(new("TURNNO"), CancellationToken.None).GetAwaiter().GetResult();
        Check(otherApp is UnauthorizedObjectResult && repo.ChallengeCalls == 0, "Google challenge must not be issued for another application");
    }

    private static void ChallengeIsHashedAndShortLived()
    {
        var repo = new Repository();
        var controller = Controller(repo, new TokenValidator(new GoogleVerifiedIdentity("google-subject", "nonce")), "http://localhost:4200");
        var result = controller.CreateGoogleLoginChallenge(new("ELFARO"), CancellationToken.None).GetAwaiter().GetResult();
        Check(result is OkObjectResult, "Faro challenge must succeed for the configured origin");
        var value = ((OkObjectResult)result).Value!;
        var nonce = (string)value.GetType().GetProperty(nameof(GoogleLoginChallengeResponse.Nonce))!.GetValue(value)!;
        var expiresAt = (DateTime)value.GetType().GetProperty(nameof(GoogleLoginChallengeResponse.ExpiresAt))!.GetValue(value)!;
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(nonce));
        Check(repo.ChallengeCalls == 1 && CryptographicOperations.FixedTimeEquals(expectedHash, repo.ChallengeHash!), "Only the nonce hash may be stored");
        Check(expiresAt > DateTime.UtcNow && expiresAt <= DateTime.UtcNow.AddMinutes(5), "Challenge response must use the SP's short expiration");
    }

    private static void GoogleLoginCreatesOnlyInternalSession()
    {
        var repo = new Repository();
        var nonce = "test-nonce-spec003";
        var validator = new TokenValidator(new GoogleVerifiedIdentity("google-subject-spec003", nonce));
        var controller = Controller(repo, validator, "http://localhost:4200");
        var result = controller.LoginWithGoogle(new("synthetic-credential", "ELFARO", "invite-code"), CancellationToken.None).GetAwaiter().GetResult();
        Check(result is OkObjectResult, "A verified invited Faro identity must receive a session");
        Check(repo.CompletedSubject == "google-subject-spec003" && repo.CompletedApplicationId == FaroId, "SP must receive only the verified Google sub and Faro application");
        Check(CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes("invite-code")), repo.InvitationCodeHash!), "Invitation code must be hashed before passing to the repository");
        Check(repo.SavedRefreshTokens == 1 && repo.LoggedInUsers == 1, "Successful Google login must persist an internal refresh hash and login record");

        var body = ((OkObjectResult)result).Value!;
        var accessToken = (string)body.GetType().GetProperty("accessToken")!.GetValue(body)!;
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(accessToken);
        Check(jwt.Claims.Any(claim => claim.Type == JwtRegisteredClaimNames.Sub && claim.Value == Repository.InternalUserId.ToString()), "The internal JWT subject must be the Mantarraya UserId");
        Check(jwt.Claims.Any(claim => claim.Type == "applicationCode" && claim.Value == "ELFARO"), "The internal JWT must be scoped to Faro");
        Check(!accessToken.Contains("google-subject-spec003", StringComparison.Ordinal), "The raw Google sub must not be used as the internal session subject");
    }

    private static void InvalidGoogleAndIneligibleMemberAreDenied()
    {
        var repo = new Repository();
        var invalidController = Controller(repo, new TokenValidator(null), "http://localhost:4200");
        var invalid = invalidController.LoginWithGoogle(new("bad-token", "ELFARO", null), CancellationToken.None).GetAwaiter().GetResult();
        Check(invalid is UnauthorizedObjectResult && repo.CompleteCalls == 0 && repo.SavedRefreshTokens == 0, "Invalid Google token must not call the SP or create a session");

        repo.Eligible = false;
        var validController = Controller(repo, new TokenValidator(new GoogleVerifiedIdentity("unapproved-subject", "nonce")), "http://localhost:4200");
        var denied = validController.LoginWithGoogle(new("valid-token", "ELFARO", null), CancellationToken.None).GetAwaiter().GetResult();
        Check(denied is UnauthorizedObjectResult && repo.SavedRefreshTokens == 0, "A valid Google identity without Faro eligibility must not receive a session");
    }

    private static void LegacyPasswordLoginCannotCreateFaroSession()
    {
        var repo = new Repository();
        var controller = Controller(repo, new TokenValidator(null), "http://localhost:4200");
        var result = controller.Login(new AuthController.LoginRequest("synthetic-user", "synthetic-password", "ELFARO")).GetAwaiter().GetResult();
        Check(result is UnauthorizedObjectResult && repo.SavedRefreshTokens == 0, "Legacy password login must not bypass Google authentication for Faro");
    }

    private static AuthController Controller(Repository repo, IGoogleIdTokenValidator validator, string origin)
    {
        var controller = new AuthController(repo, new PasswordHasher(), null!, null!, null!, Config, null!, validator);
        var context = new DefaultHttpContext();
        context.Request.Headers.Origin = origin;
        controller.ControllerContext = new ControllerContext { HttpContext = context };
        return controller;
    }

    private static void Check(bool value, string message) => EmployeePhoneTests.Check(value, message);

    private sealed class TokenValidator(GoogleVerifiedIdentity? identity) : IGoogleIdTokenValidator
    {
        public Task<GoogleVerifiedIdentity?> ValidateAsync(string idToken, CancellationToken cancellationToken) => Task.FromResult(identity);
    }

    private sealed class Repository : AuthRepository
    {
        public static readonly Guid InternalUserId = Guid.Parse("00000000-0000-0000-0000-000000000003");
        public int ChallengeCalls, CompleteCalls, SavedRefreshTokens, LoggedInUsers;
        public byte[]? ChallengeHash, InvitationCodeHash;
        public Guid CompletedApplicationId;
        public string? CompletedSubject;
        public bool Eligible = true;

        public Repository() : base(Config) { }

        public override Task<Guid?> ResolveApplicationIdAsync(string applicationCode) =>
            Task.FromResult<Guid?>(string.Equals(applicationCode, "ELFARO", StringComparison.OrdinalIgnoreCase) ? FaroId : null);

        public override Task<string?> GetApplicationCodeAsync(Guid applicationId) =>
            Task.FromResult<string?>(applicationId == FaroId ? "ELFARO" : null);

        public override Task<DateTime?> StoreGoogleChallengeAsync(Guid applicationId, byte[] challengeHash)
        {
            ChallengeCalls++;
            ChallengeHash = challengeHash;
            return Task.FromResult<DateTime?>(DateTime.UtcNow.AddMinutes(5));
        }

        public override Task<IReadOnlyList<GoogleSessionUserRow>> CompleteGoogleLoginAsync(Guid applicationId, string providerSubject, byte[] challengeHash, byte[]? invitationCodeHash)
        {
            CompleteCalls++;
            CompletedApplicationId = applicationId;
            CompletedSubject = providerSubject;
            InvitationCodeHash = invitationCodeHash;
            IReadOnlyList<GoogleSessionUserRow> rows = Eligible
                ? [new GoogleSessionUserRow { UserId = InternalUserId, UserName = "internal-user", Email = "internal@example.invalid", RoleName = "FARO_ADMIN" }]
                : [];
            return Task.FromResult(rows);
        }

        public override Task SaveRefreshTokenAsync(Guid userId, byte[] tokenHash, DateTime expiresAt, Guid? applicationId = null)
        { SavedRefreshTokens++; return Task.CompletedTask; }
        public override Task LogLoginAsync(Guid userId) { LoggedInUsers++; return Task.CompletedTask; }
        public override Task<(UserWithRoleRow? user, List<string> roles)> GetUserWithRolesAsync(string userName, Guid? applicationId = null) =>
            Task.FromResult<(UserWithRoleRow?, List<string>)>((new UserWithRoleRow
            {
                Id = InternalUserId,
                UserName = userName,
                Email = "internal@example.invalid",
                PasswordHash = new byte[32],
                PasswordSalt = new byte[32],
                IsActive = true,
                EmailActivated = true,
                SalesActivationStatus = true
            }, ["FARO_ADMIN"]));
    }
}

internal static class GoogleIdTokenValidatorTests
{
    private const string ClientId = "spec003-client-id";
    private static readonly string[] Issuers = ["https://accounts.google.com", "accounts.google.com"];

    public static void Run()
    {
        using var trustedRsa = RSA.Create(2048);
        using var otherRsa = RSA.Create(2048);
        var trustedKey = new RsaSecurityKey(trustedRsa) { KeyId = "test-google-key" };
        var config = new OpenIdConnectConfiguration();
        config.SigningKeys.Add(trustedKey);
        var appConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Auth:Google:ClientId"] = ClientId
        }).Build();
        var validator = new GoogleIdTokenValidator(appConfig, new StaticConfigurationManager<OpenIdConnectConfiguration>(config));

        var valid = validator.ValidateAsync(Token(trustedRsa, Issuers[0], ClientId, DateTime.UtcNow.AddMinutes(5)), CancellationToken.None).GetAwaiter().GetResult();
        Check(valid is { Subject: "google-subject", Nonce: "fresh-nonce" }, "Signed Google token with exact issuer, audience and nonce must validate");

        Check(validator.ValidateAsync(Token(trustedRsa, Issuers[0], "other-client", DateTime.UtcNow.AddMinutes(5)), CancellationToken.None).GetAwaiter().GetResult() is null, "Wrong client audience must be rejected");
        Check(validator.ValidateAsync(Token(trustedRsa, "https://issuer.invalid", ClientId, DateTime.UtcNow.AddMinutes(5)), CancellationToken.None).GetAwaiter().GetResult() is null, "Wrong issuer must be rejected");
        Check(validator.ValidateAsync(Token(trustedRsa, Issuers[0], ClientId, DateTime.UtcNow.AddSeconds(-2)), CancellationToken.None).GetAwaiter().GetResult() is null, "Expired token must be rejected without grace period");
        Check(validator.ValidateAsync(Token(otherRsa, Issuers[0], ClientId, DateTime.UtcNow.AddMinutes(5)), CancellationToken.None).GetAwaiter().GetResult() is null, "Token signed by an untrusted key must be rejected");
    }

    private static string Token(RSA rsa, string issuer, string audience, DateTime expiresAt)
    {
        var key = new RsaSecurityKey(rsa) { KeyId = "test-google-key" };
        var notBefore = expiresAt <= DateTime.UtcNow
            ? expiresAt.AddMinutes(-5)
            : DateTime.UtcNow.AddSeconds(-2);
        var jwt = new JwtSecurityToken(
            issuer,
            audience,
            [new Claim(JwtRegisteredClaimNames.Sub, "google-subject"), new Claim("nonce", "fresh-nonce")],
            notBefore: notBefore,
            expires: expiresAt,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.RsaSha256));
        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }

    private static void Check(bool value, string message) => EmployeePhoneTests.Check(value, message);

    private sealed class StaticConfigurationManager<T>(T configuration) : IConfigurationManager<T> where T : class
    {
        public Task<T> GetConfigurationAsync(CancellationToken cancel) => Task.FromResult(configuration);
        public void RequestRefresh() { }
    }
}
