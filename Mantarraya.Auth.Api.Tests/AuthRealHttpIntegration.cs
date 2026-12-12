using Dapper;
using Mantarraya.Auth.Api.Controllers;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Credenciales por stdin únicamente; no incluirlas en archivos, resultados ni logs.
internal static class AuthRealHttpIntegration
{
    internal sealed record Input(string UserName, string Password, string ApplicationCode);
    internal static async Task<int> RunAsync(string root, string environment)
    {
        var inputs = JsonSerializer.Deserialize<Input[]>(await Console.In.ReadToEndAsync(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        if (inputs.Length != 2 || !inputs.Select(i => i.ApplicationCode).Order().SequenceEqual(new[] { "TPREFACCIONES", "TURNNO" }))
            throw new InvalidOperationException("Solo las dos aplicaciones autorizadas.");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = Path.GetFullPath(root), EnvironmentName = environment,
            ApplicationName = typeof(AuthRepository).Assembly.GetName().Name
        });
        var config = builder.Configuration;
        var raw = config.GetConnectionString("DefaultConnection");
        var target = new SqlConnectionStringBuilder(raw);
        if (target.DataSource != "tcp:sql-mantarraya.database.windows.net,1433" || target.InitialCatalog != "MarVirtualDb" || target.UserID != "sqladmin")
            throw new InvalidOperationException("Destino/identidad no autorizado.");
        await using var sql = new SqlConnection(raw);
        await sql.OpenAsync();
        // Asegurar que las escrituras normales no tienen efectos mediante triggers desconocidos.
        if (await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.triggers WHERE is_disabled=0 AND parent_id IN (OBJECT_ID('security.Users'),OBJECT_ID('security.RefreshTokens'))") != 0)
            throw new InvalidOperationException("Triggers de sesiones requieren revisión antes de probar.");
        var repo = new TrackedRepository(config, sql);
        using var host = new ApiHttpHarness(auth: new AuthController(repo, new PasswordHasher(), null!, null!, null!, config, null!), tokenConfig: config);
        host.Client.DefaultRequestHeaders.Authorization = null;
        var failures = 0;
        try
        {
            foreach (var input in inputs)
            {
                try
                {
                    using var login = await host.Client.PostAsJsonAsync("/api/auth/login", input);
                    Console.WriteLine($"{input.ApplicationCode} login HTTP {(int)login.StatusCode}.");
                    if (login.StatusCode != HttpStatusCode.OK)
                    {
                        failures++;
                        // Solo clasificar mensajes conocidos; nunca publicar respuesta arbitraria.
                        var message = await login.Content.ReadAsStringAsync();
                        var category = message.Contains("contrasena es invalida") ? "invalid-credentials" :
                            message.Contains("inactiva") ? "inactive" : message.Contains("bloqueada") ? "blocked" :
                            message.Contains("registrado") ? "user-or-membership-not-found" : "rejected-or-internal-error";
                        Console.WriteLine($"FAIL {input.ApplicationCode}: {category}; no account changes.");
                        continue;
                    }
                    using var body = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
                    var access = body.RootElement.GetProperty("accessToken").GetString()!;
                    var refresh = body.RootElement.GetProperty("refreshToken").GetString()!;
                    var appId = await repo.ResolveApplicationIdAsync(input.ApplicationCode);
                    var (member, expectedRoles) = await repo.GetUserWithRolesAsync(input.UserName, appId);
                    Check(member is not null, "Membership");
                    Validate(access, input.ApplicationCode, appId!.Value, expectedRoles);
                    Check(body.RootElement.GetProperty("applicationCode").GetString() == input.ApplicationCode, "Response code");
                    var saved = await repo.GetRefreshTokenAsync(Hash(refresh), appId.Value);
                    Check(saved is not null && saved.UserId == member!.Id && saved.RevokedAt is null, "Stored refresh belongs to user/application");
                    Console.WriteLine($"PASS {input.ApplicationCode}: signed JWT, application claims, catalog roles and stored refresh verified.");
                    var other = input.ApplicationCode == "TURNNO" ? "TPREFACCIONES" : "TURNNO";
                    using var cross = await Refresh(refresh, other);
                    Check(cross.StatusCode == HttpStatusCode.Unauthorized, "Cross-application refresh rejects");
                    Check((await repo.GetRefreshTokenAsync(Hash(refresh), appId.Value))!.RevokedAt is null, "Cross refresh preserves original session");
                    Console.WriteLine($"PASS {input.ApplicationCode}: cross-application refresh HTTP 401; original session preserved.");
                    using var rotated = await Refresh(refresh, input.ApplicationCode);
                    Check(rotated.StatusCode == HttpStatusCode.OK, "Own refresh");
                    using var rotatedBody = JsonDocument.Parse(await rotated.Content.ReadAsStringAsync());
                    var nextRefresh = rotatedBody.RootElement.GetProperty("refreshToken").GetString()!;
                    Validate(rotatedBody.RootElement.GetProperty("accessToken").GetString()!, input.ApplicationCode, appId.Value, expectedRoles);
                    Check((await repo.GetRefreshTokenAsync(Hash(refresh), appId.Value))!.RevokedAt is not null, "Old refresh revoked");
                    Check((await repo.GetRefreshTokenAsync(Hash(nextRefresh), appId.Value))!.UserId == member!.Id, "New refresh owner");
                    using var replay = await Refresh(refresh, input.ApplicationCode);
                    Check(replay.StatusCode == HttpStatusCode.Unauthorized, "Old refresh replay");
                    Console.WriteLine($"PASS {input.ApplicationCode}: own refresh HTTP 200; rotation and replay HTTP 401 verified.");
                    host.Client.DefaultRequestHeaders.Authorization = new("Bearer", access);
                    using var rag = host.Post("{\"employeeId\":0}");
                    Check(rag.StatusCode == (input.ApplicationCode == "TURNNO" ? HttpStatusCode.BadRequest : HttpStatusCode.Forbidden), "RAG application boundary");
                    host.Client.DefaultRequestHeaders.Authorization = null;
                    Console.WriteLine($"PASS {input.ApplicationCode}: actual-token RAG policy HTTP {(int)rag.StatusCode}; no employee SQL consultation.");
                    using var logout = await host.Client.PostAsJsonAsync("/api/auth/logout", new { refreshToken = nextRefresh, applicationCode = input.ApplicationCode });
                    Check(logout.StatusCode == HttpStatusCode.OK, "Logout");
                    using var afterLogout = await Refresh(nextRefresh, input.ApplicationCode);
                    Check(afterLogout.StatusCode == HttpStatusCode.Unauthorized, "Logged out refresh rejected");
                    Console.WriteLine($"PASS {input.ApplicationCode}: logout HTTP 200, subsequent refresh HTTP 401.");
                }
                catch (Exception exception)
                {
                    failures++;
                    Console.WriteLine($"FAIL {input.ApplicationCode}: {exception.GetType().Name}; sensitive details suppressed.");
                    host.Client.DefaultRequestHeaders.Authorization = null;
                }
            }
        }
        finally
        {
            foreach (var own in repo.Created)
            {
                var deleted = await sql.ExecuteAsync("DELETE FROM security.RefreshTokens WHERE UserId=@UserId AND ApplicationId=@ApplicationId AND TokenHash=@TokenHash", own);
                Check(await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM security.RefreshTokens WHERE UserId=@UserId AND ApplicationId=@ApplicationId AND TokenHash=@TokenHash", own) == 0, "Own token cleanup");
                Console.WriteLine($"PASS cleanup own refresh rows={deleted}; existing sessions preserved.");
            }
            Console.WriteLine("LastLoginAt retained as audit of actual successful login/refresh; users/roles/memberships unchanged.");
        }
        Console.WriteLine($"Real HTTP application cases=2; failed={failures}.");
        return failures == 0 ? 0 : 2;
        Task<HttpResponseMessage> Refresh(string token, string code) => host.Client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = token, applicationCode = code });
        void Validate(string token, string code, Guid id, List<string> roles)
        {
            var handler = new JwtSecurityTokenHandler();
            handler.ValidateToken(token, new TokenValidationParameters
            {
                ValidIssuer = config["Jwt:Issuer"], ValidAudience = config["Jwt:Audience"],
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt:Key"]!)),
                ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true, ValidateIssuerSigningKey = true
            }, out _);
            var jwt = handler.ReadJwtToken(token);
            Check(jwt.Claims.Single(c => c.Type == "applicationCode").Value == code, "JWT applicationCode");
            Check(Guid.Parse(jwt.Claims.Single(c => c.Type == "applicationId").Value) == id, "JWT applicationId");
            var actual = jwt.Claims.Where(c => c.Type == "role" || c.Type == System.Security.Claims.ClaimTypes.Role).Select(c => c.Value).Order().ToArray();
            Check(actual.SequenceEqual(roles.Order()), "JWT roles match current catalog");
        }
    }
    private static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
    }
    private sealed class TrackedRepository(IConfiguration config, SqlConnection sql) : AuthRepository(config)
    {
        public sealed record Own(Guid UserId, Guid ApplicationId, byte[] TokenHash);
        public List<Own> Created { get; } = new();
        public override async Task SaveRefreshTokenAsync(Guid userId, byte[] tokenHash, DateTime expiresAt, Guid? applicationId = null)
        {
            var own = new Own(userId, applicationId ?? ApplicationId, tokenHash);
            if (await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM security.RefreshTokens WHERE TokenHash=@TokenHash", own) != 0)
                throw new InvalidOperationException("Token collision; no existing token touched.");
            Created.Add(own);
            await base.SaveRefreshTokenAsync(userId, tokenHash, expiresAt, applicationId);
        }
    }
}
