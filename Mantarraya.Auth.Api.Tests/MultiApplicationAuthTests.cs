using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Mantarraya.Auth.Api.Controllers;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Services;
using Microsoft.Extensions.Configuration;

internal static class MultiApplicationAuthTests
{
    public static IEnumerable<(string Name, Action Test)> All => new[]
    {
        ("Multiapp HTTP logs in with canonical claims for two apps and catalog third", (Action)Catalog),
        ("Multiapp HTTP rejects credentials membership inactive apps and account states", (Action)Reject),
        ("Multiapp HTTP isolates refresh and logout and rechecks membership", (Action)Refresh),
        ("Multiapp HTTP preserves guest and authorized member without roles", (Action)Guest),
        ("Multiapp HTTP preserves input errors and controlled internal failure", (Action)InputAndFailure)
    };
    internal static IConfiguration Config => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Auth:ApplicationId"] = "BF3272BB-B4FF-F011-8330-000D3A6CF769",
        ["Auth:GuestUserName"] = "guest",
        ["Jwt:Key"] = "synthetic-spec005-auth-test-key-at-least-32-characters",
        ["Jwt:Issuer"] = "local-test", ["Jwt:Audience"] = "local-test",
        ["Jwt:ExpiresMinutes"] = "5", ["Jwt:RefreshTokenDays"] = "1"
    }).Build();
    private static ApiHttpHarness Host(Repository repo) => new(auth: new AuthController(repo, new PasswordHasher(), null!, null!, null!, Config, null!));
    private static HttpResponseMessage Login(ApiHttpHarness host, string code, string? user = "synthetic", string? password = "synthetic-test-password") =>
        host.Client.PostAsJsonAsync("/api/auth/login", new { userName = user, password, applicationCode = code }).Result;
    private static string Token(HttpResponseMessage response, string property)
    {
        using var json = JsonDocument.Parse(response.Content.ReadAsStringAsync().Result);
        return json.RootElement.GetProperty(property).GetString()!;
    }
    private static void Catalog()
    {
        var repo = new Repository();
        using var host = Host(repo);
        repo.Apps.Add(Guid.Parse("00000000-0000-0000-0000-000000000003"), "THIRD");
        foreach (var app in repo.Apps)
        {
            using var response = Login(host, app.Value.ToLowerInvariant());
            Check(response.StatusCode == HttpStatusCode.OK, "Authorized catalog application must log in");
            var jwt = new JwtSecurityTokenHandler().ReadJwtToken(Token(response, "accessToken"));
            Check(jwt.Claims.Single(c => c.Type == "applicationId").Value == app.Key.ToString(), "Application Id claim mismatch");
            Check(jwt.Claims.Single(c => c.Type == "applicationCode").Value == app.Value, "Application code must be canonical");
            Check(jwt.Claims.Any(c => c.Value == "ROLE_" + app.Value), "Roles must belong to requested app");
            Check(repo.Stored.Last().App == app.Key, "Refresh must be stored under requested app");
        }
    }
    private static void Reject()
    {
        var repo = new Repository();
        using var host = Host(repo);
        using var unknown = Login(host, "UNKNOWN"); Check(unknown.StatusCode == HttpStatusCode.Unauthorized, "Unknown app must reject");
        using var badPassword = Login(host, "TPREFACCIONES", password: "wrong"); Check(badPassword.StatusCode == HttpStatusCode.Unauthorized, "Invalid credentials must reject");
        repo.Member = false;
        using var noMember = Login(host, "TPREFACCIONES"); Check(noMember.StatusCode == HttpStatusCode.Unauthorized, "No membership must reject");
        repo.Member = true;
        foreach (var flag in new[] { "inactive", "blocked", "deleted", "email", "sales", "unreviewed" })
        {
            repo.State = flag;
            using var rejected = Login(host, "TPREFACCIONES"); Check(rejected.StatusCode == HttpStatusCode.Unauthorized, "Account state must reject");
        }
        repo.State = "ok";
        repo.Apps.Remove(repo.ApplicationId);
        using var disabled = Login(host, "TPREFACCIONES"); Check(disabled.StatusCode == HttpStatusCode.Unauthorized, "Disabled app must reject");
        Check(repo.Stored.Count == 0, "Rejections must not save sessions");
    }
    private static void Refresh()
    {
        var repo = new Repository();
        using var host = Host(repo);
        using var login = Login(host, "TURNNO"); Check(login.StatusCode == HttpStatusCode.OK, "TURNNO login must work");
        var refresh = Token(login, "refreshToken");
        using var cross = host.Client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = refresh, applicationCode = "TPREFACCIONES" }).Result;
        Check(cross.StatusCode == HttpStatusCode.Unauthorized && repo.Revoked == 0, "Cross app refresh must not rotate");
        using var crossLogout = host.Client.PostAsJsonAsync("/api/auth/logout", new { refreshToken = refresh, applicationCode = "TPREFACCIONES" }).Result;
        Check(crossLogout.StatusCode == HttpStatusCode.OK && repo.Revoked == 0, "Cross app logout must not revoke another app");
        repo.Member = false;
        using var removed = host.Client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = refresh, applicationCode = "TURNNO" }).Result;
        Check(removed.StatusCode == HttpStatusCode.Unauthorized && repo.Revoked == 0, "Revoked membership must reject before rotation");
        repo.Member = true; repo.State = "blocked";
        using var blocked = host.Client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = refresh, applicationCode = "TURNNO" }).Result;
        Check(blocked.StatusCode == HttpStatusCode.Unauthorized, "Blocked account must not refresh");
        repo.State = "ok";
        using var renewed = host.Client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = refresh, applicationCode = "turnno" }).Result;
        Check(renewed.StatusCode == HttpStatusCode.OK && repo.Revoked == 1, "Valid refresh must rotate once");
        var newToken = Token(renewed, "refreshToken");
        using var replay = host.Client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = refresh, applicationCode = "TURNNO" }).Result;
        Check(replay.StatusCode == HttpStatusCode.Unauthorized, "Revoked refresh cannot be replayed");
        using var logout = host.Client.PostAsJsonAsync("/api/auth/logout", new { refreshToken = newToken, applicationCode = "TURNNO" }).Result;
        Check(logout.StatusCode == HttpStatusCode.OK && repo.Revoked == 2, "Logout must revoke in requested app");
        using var nextLogin = Login(host, "TURNNO");
        var expiredToken = Token(nextLogin, "refreshToken");
        repo.Stored.Last().Row.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        using var expired = host.Client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = expiredToken, applicationCode = "TURNNO" }).Result;
        Check(expired.StatusCode == HttpStatusCode.Unauthorized && repo.Revoked == 2, "Expired session must not rotate");
    }
    private static void Guest()
    {
        var repo = new Repository(); using var host = Host(repo);
        using var guest = Login(host, "TURNNO", null, null);
        Check(guest.StatusCode == HttpStatusCode.OK, "Guest preserves configured app");
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(Token(guest, "accessToken"));
        Check(jwt.Claims.Any(c => c.Type == "applicationId" && c.Value == repo.ApplicationId.ToString()), "Guest stays on configured application");
        repo.NoRoles = true;
        using var member = Login(host, "TPREFACCIONES");
        Check(member.StatusCode == HttpStatusCode.OK, "Confirmed member with no roles remains distinguishable from absent member");
    }
    private static void InputAndFailure()
    {
        var repo = new Repository(); using var host = Host(repo);
        using var missingPassword = Login(host, "TURNNO", password: null);
        Check(missingPassword.StatusCode == HttpStatusCode.BadRequest, "Partial credentials must return 400");
        using var missingCode = Login(host, "");
        Check(missingCode.StatusCode == HttpStatusCode.BadRequest, "Missing application must return 400");
        repo.FailCatalog = true;
        using var failure = Login(host, "TURNNO");
        Check(failure.StatusCode == HttpStatusCode.InternalServerError, "Internal login failure must return controlled 500");
        Check(!failure.Content.ReadAsStringAsync().Result.Contains("synthetic-private-diagnostic"), "Internal error must not expose diagnostics");
    }
    private static void Check(bool value, string message) => EmployeePhoneTests.Check(value, message);
    internal sealed class Repository : AuthRepository
    {
        public Repository() : base(Config) { }
        public Dictionary<Guid, string> Apps = new()
        {
            [Guid.Parse("9CEDF724-D6FE-F011-832E-0022487BBE5D")] = "TURNNO",
            [Guid.Parse("BF3272BB-B4FF-F011-8330-000D3A6CF769")] = "TPREFACCIONES"
        };
        public bool Member = true, NoRoles, FailCatalog;
        public string State = "ok";
        public int Revoked;
        public readonly List<(Guid App, RefreshTokenRow Row)> Stored = new();
        private readonly Guid UserId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        public override Task<Guid?> ResolveApplicationIdAsync(string code) => FailCatalog
            ? throw new InvalidOperationException("synthetic-private-diagnostic")
            : Task.FromResult<Guid?>(Apps.Where(a => a.Value.Equals(code, StringComparison.OrdinalIgnoreCase)).Select(a => (Guid?)a.Key).FirstOrDefault());
        public override Task<string?> GetApplicationCodeAsync(Guid id) => Task.FromResult(Apps.GetValueOrDefault(id));
        public override Task<(UserWithRoleRow? user, List<string> roles)> GetUserWithRolesAsync(string name, Guid? applicationId = null)
        {
            if (!Member || !Apps.ContainsKey(applicationId!.Value)) return Task.FromResult<(UserWithRoleRow?, List<string>)>((null, new()));
            var (hash, salt) = new PasswordHasher().HashPassword("synthetic-test-password");
            var user = new UserWithRoleRow { Id = UserId, UserName = name, Email = "synthetic@example.invalid", PasswordHash = hash, PasswordSalt = salt,
                IsActive = State != "inactive", IsBlocked = State == "blocked", IsDeleted = State == "deleted", EmailActivated = State != "email",
                SalesActivationStatus = State == "unreviewed" ? null : State != "sales" };
            return Task.FromResult<(UserWithRoleRow?, List<string>)>((user, NoRoles ? new() : new() { name == "guest" ? "GUEST" : "ROLE_" + Apps[applicationId.Value] }));
        }
        public override Task<UserRow?> GetUserByIdAsync(Guid id) => Task.FromResult<UserRow?>(new() { Id = UserId, UserName = "synthetic", Email = "synthetic@example.invalid", IsActive = State != "inactive" });
        public override Task LogLoginAsync(Guid id) => Task.CompletedTask;
        public override Task SaveRefreshTokenAsync(Guid userId, byte[] tokenHash, DateTime expiresAt, Guid? applicationId = null)
        {
            Stored.Add((applicationId!.Value, new() { Id = Guid.NewGuid(), UserId = userId, TokenHash = tokenHash, ExpiresAt = expiresAt }));
            return Task.CompletedTask;
        }
        public override Task<RefreshTokenRow?> GetRefreshTokenAsync(byte[] hash, Guid? applicationId = null) => Task.FromResult(Stored.FirstOrDefault(s => s.App == applicationId && CryptographicOperations.FixedTimeEquals(s.Row.TokenHash, hash)).Row);
        public override Task RevokeRefreshTokenAsync(Guid id, Guid? applicationId = null)
        {
            var row = Stored.Single(s => s.App == applicationId && s.Row.Id == id).Row;
            row.RevokedAt = DateTime.UtcNow; Revoked++; return Task.CompletedTask;
        }
    }
}
