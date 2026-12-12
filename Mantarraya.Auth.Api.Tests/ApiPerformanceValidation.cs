using Dapper;
using Mantarraya.Auth.Api.Controllers;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using System.Diagnostics;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Opt-in, versiones reales, credenciales por stdin y limpieza exacta de datos propios.
internal static class ApiPerformanceValidation
{
    internal static async Task<int> RunAsync(string root, string environment, string baselinePath, DateTimeOffset deadline, string? resumePath = null)
    {
        void Gate() { if (DateTimeOffset.UtcNow >= deadline.AddSeconds(-45)) throw new TimeoutException("Ventana agotada; solo limpieza."); }
        Gate();
        var inputs = JsonSerializer.Deserialize<AuthRealHttpIntegration.Input[]>(await Console.In.ReadToEndAsync(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var input = inputs.Single(x => x.ApplicationCode == "TURNNO");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = Path.GetFullPath(root), EnvironmentName = environment, ApplicationName = typeof(AuthRepository).Assembly.GetName().Name });
        var config = builder.Configuration;
        var provider = new AzureKeyVaultSecretProvider(config);
        var turnnoRaw = await provider.GetSecretAsync("sql-default-connection");
        var authRaw = config.GetConnectionString("DefaultConnection")!;
        foreach (var item in new[] { ("AUTH", authRaw), ("TURNNO", turnnoRaw) })
        {
            var target = new SqlConnectionStringBuilder(item.Item2);
            if (target.DataSource != "tcp:sql-mantarraya.database.windows.net,1433" || target.InitialCatalog != "MarVirtualDb" || target.UserID != "sqladmin") throw new InvalidOperationException("Destino no autorizado.");
            Console.WriteLine($"{item.Item1} server={target.DataSource}; database={target.InitialCatalog}; identity verified; TURNNO TEST / security production per user authorization.");
        }
        await using var sql = new SqlConnection(turnnoRaw); await sql.OpenAsync();
        await using var authSql = new SqlConnection(authRaw); await authSql.OpenAsync();
        if (await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.triggers WHERE is_disabled=0 AND parent_id=OBJECT_ID('TURNNO.Employees')") != 0 || await authSql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.triggers WHERE is_disabled=0 AND parent_id IN (OBJECT_ID('security.Users'),OBJECT_ID('security.RefreshTokens'))") != 0) throw new InvalidOperationException("Triggers requieren revisión.");
        var repo = new AuthRepository(config);
        var appId = (await repo.ResolveApplicationIdAsync("TURNNO"))!.Value;
        var (member, _) = await repo.GetUserWithRolesAsync(input.UserName, appId);
        if (member is null || appId != Guid.Parse("9CEDF724-D6FE-F011-832E-0022487BBE5D")) throw new InvalidOperationException("Cuenta/aplicación no disponible.");
        var priorTokens = (await authSql.QueryAsync<Guid>("SELECT Id FROM security.RefreshTokens WHERE UserId=@UserId AND ApplicationId=@AppId", new { UserId = member.Id, AppId = appId })).ToHashSet();
        var baseline = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(baselinePath));
        Type Old(string suffix) => baseline.GetType("Mantarraya.Auth.Api." + suffix, true)!;
        var oldProvider = Activator.CreateInstance(Old("Services.AzureKeyVaultSecretProvider"), config)!;
        var oldRaw = await (Task<string>)Old("Services.AzureKeyVaultSecretProvider").GetMethod("GetSecretAsync")!.Invoke(oldProvider, new object[] { "sql-default-connection", CancellationToken.None })!;
        if (oldRaw != turnnoRaw) throw new InvalidOperationException("Conexión histórica no comparable.");
        var oldBio = Activator.CreateInstance(Old("Data.TurnnoEmployeeBiometricsRepository"), oldProvider)!;
        var oldRagType = Old("Controllers.Rag.RagTurnnoController");
        var oldLogger = typeof(NullLogger<>).MakeGenericType(oldRagType).GetField("Instance")!.GetValue(null);
        var oldRag = Activator.CreateInstance(oldRagType, new object?[] { null, null, null, oldBio, oldLogger })!;
        var oldAuth = Activator.CreateInstance(Old("Controllers.AuthController"), new object?[] { Activator.CreateInstance(Old("Data.AuthRepository"), config), Activator.CreateInstance(Old("Services.PasswordHasher")), null, null, null, config, null })!;
        using var previous = new Host(baseline, oldAuth, oldRag, config);
        using var current = new Host(typeof(AuthController).Assembly, new AuthController(repo, new PasswordHasher(), null!, null!, null!, config, null!), new RagTurnnoController(null!, null!, null, new TurnnoEmployeeBiometricsRepository(provider), NullLogger<RagTurnnoController>.Instance), config);
        var tag = "SPECPERF" + string.Concat(Guid.NewGuid().ToString("N").Select(c => (char)('A' + c % 26)));
        var curp = "ZZ" + tag.Substring(8, 2) + "900101HZZZZZ" + Random.Shared.Next(100).ToString("00");
        if (await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM TURNNO.Employees WHERE Curp=@Curp", new { Curp = curp }) != 0) throw new InvalidOperationException("Colisión sintética.");
        var created = false; long? employeeId = null;
        var owned = new List<byte[]>(); var cleaned = 0;
        var seriesValues = resumePath is null ? new Dictionary<string, List<double>>() : JsonSerializer.Deserialize<Dictionary<string, List<double>>>(await File.ReadAllTextAsync(resumePath))!;
        var completedSeries = seriesValues.Count == 0 ? 0 : seriesValues.Values.Min(v => v.Count);
        if (seriesValues.Count != 0 && (!seriesValues.Keys.Order().SequenceEqual(new[] { "new-get", "new-login", "new-post", "old-get", "old-login" }.Order()) || seriesValues.Values.Any(v => v.Count > 2 || v.Any(d => !double.IsFinite(d) || d <= 0)))) throw new InvalidOperationException("Series previas inválidas; no reanudar.");
        Console.WriteLine($"Completed prior series supplied={completedSeries}; discard incomplete series; rewarm every remaining series.");
        var failures = 0;
        try
        {
            Gate(); created = true;
            var registered = await new TurnnoEmployeesRepository(provider).RegisterEmployeeAsync(new RegisterEmployeeRequest { Nombre = tag, PrimerApellido = "PRUEBA", Curp = curp, Telefono = "0123456789" }, new DateOnly(1990, 1, 1), CancellationToken.None);
            employeeId = registered.EmployeeId;
            if (registered.ResultCode != 0 || employeeId is null) throw new InvalidOperationException("Alta propia falló.");
            if (await sql.ExecuteScalarAsync<string>("SELECT Phone FROM TURNNO.Employees WHERE EmployeeId=@Id AND Curp=@Curp AND FirstName=@Tag", new { Id = employeeId, Curp = curp, Tag = tag }) != "0123456789") throw new InvalidOperationException("Lectura posterior falló.");
            Console.WriteLine("PASS own synthetic employee and posterior phone; no preexisting employee writes.");
            Console.WriteLine($"Runtime={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}; baselineAssembly={baseline.GetName().Name}; warmup=20; samples=200; series=3; concurrency=1; full HTTP body included; cleanup excluded from timing.");
            for (var series = completedSeries; series < 3; series++)
            {
                var order = series % 2 == 0 ? new[] { "old-get", "new-get", "new-post", "old-login", "new-login" } : new[] { "new-login", "old-login", "new-post", "new-get", "old-get" };
                var names = order.Where(n => !seriesValues.ContainsKey(n) || seriesValues[n].Count <= series).ToArray();
                var samples = names.ToDictionary(n => n, _ => new List<double>());
                for (var i = 0; i < 220; i++)
                {
                    foreach (var name in names)
                    {
                        Gate();
                        var host = name.StartsWith("old") ? previous : current;
                        var watch = Stopwatch.StartNew();
                        using var response = name.EndsWith("login") ? await host.Client.PostAsJsonAsync("/api/auth/login", input) : name.EndsWith("post") ? await host.Client.PostAsJsonAsync("/api/rag-turnno/employees/biometric-status", new { employeeId }) : await host.Client.GetAsync($"/api/rag-turnno/employees/{employeeId}/biometric-status");
                        var body = await response.Content.ReadAsStringAsync(); watch.Stop();
                        if (response.StatusCode != HttpStatusCode.OK) throw new InvalidOperationException($"Unexpected HTTP {(int)response.StatusCode} {name}");
                        using var json = JsonDocument.Parse(body);
                        if (name.EndsWith("login"))
                        {
                            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(json.RootElement.GetProperty("refreshToken").GetString()!)); owned.Add(hash);
                            if (Guid.Parse(json.RootElement.GetProperty("user").GetProperty("id").GetString()!) != member.Id || json.RootElement.GetProperty("applicationCode").GetString() != "TURNNO") throw new InvalidOperationException("Sesión no corresponde a aplicación/cuenta.");
                            await Cleanup(hash);
                        }
                        else if (json.RootElement.GetProperty("employeeId").GetInt64() != employeeId) throw new InvalidOperationException("Consulta incorrecta.");
                        if (i >= 20) samples[name].Add(watch.Elapsed.TotalMilliseconds);
                    }
                    if ((i + 1) % 50 == 0) Console.WriteLine($"PROGRESS series={series + 1}; iterations={i + 1}/220; own sessions cleaned={cleaned}.");
                }
                foreach (var name in names)
                {
                    var p95 = samples[name].Order().ElementAt(189);
                    if (!seriesValues.ContainsKey(name)) seriesValues[name] = new();
                    seriesValues[name].Add(p95);
                    Console.WriteLine($"PERF series={series + 1}; endpoint={name}; p95Ms={p95:F2}; samples=200.");
                }
            }
            Compare("new-get", "old-get"); Compare("new-login", "old-login"); Compare("new-post", "new-get");
        }
        catch (Exception exception)
        {
            failures++; Console.WriteLine($"FAIL performance {exception.GetType().Name}; sensitive details suppressed; completed series={seriesValues.Values.Select(v => v.Count).DefaultIfEmpty().Min()}.");
        }
        finally
        {
            foreach (var hash in owned.ToArray()) await Cleanup(hash);
            var afterTokens = (await authSql.QueryAsync<Guid>("SELECT Id FROM security.RefreshTokens WHERE UserId=@UserId AND ApplicationId=@AppId", new { UserId = member.Id, AppId = appId })).ToHashSet();
            if (!afterTokens.SetEquals(priorTokens)) { failures++; Console.WriteLine("FAIL session set differs from preflight; unknown rows retained, never delete preexisting sessions."); }
            else Console.WriteLine($"PASS own refresh cleanup={cleaned}; prior session IDs unchanged; LastLoginAt retained as normal audit.");
            if (created)
            {
                var deleted = await sql.ExecuteAsync("DELETE FROM TURNNO.Employees WHERE Curp=@Curp AND FirstName=@Tag AND FirstLastName='PRUEBA'", new { Curp = curp, Tag = tag });
                if (await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM TURNNO.Employees WHERE Curp=@Curp AND FirstName=@Tag", new { Curp = curp, Tag = tag }) != 0) { failures++; Console.WriteLine("FAIL own employee cleanup."); }
                else Console.WriteLine($"PASS own employee cleanup rows={deleted}; posterior absence verified.");
            }
        }
        Console.WriteLine($"PERFORMANCE failed={failures}; completed at {DateTimeOffset.UtcNow:O}."); return failures == 0 ? 0 : 2;
        async Task Cleanup(byte[] hash)
        {
            var own = new { UserId = member.Id, AppId = appId, Hash = hash };
            var result = await authSql.QuerySingleAsync<CleanupResult>("DELETE FROM security.RefreshTokens WHERE UserId=@UserId AND ApplicationId=@AppId AND TokenHash=@Hash; SELECT @@ROWCOUNT AS Deleted,(SELECT COUNT(*) FROM security.RefreshTokens WHERE UserId=@UserId AND ApplicationId=@AppId AND TokenHash=@Hash) AS Remaining;", own);
            if (result.Remaining != 0) throw new InvalidOperationException("Limpieza falló.");
            cleaned += result.Deleted; owned.Remove(hash);
        }
        void Compare(string candidate, string reference)
        {
            var a = seriesValues[candidate].Order().ElementAt(1); var b = seriesValues[reference].Order().ElementAt(1); var limit = b + Math.Max(.2 * b, 20);
            var pass = a <= limit; if (!pass) failures++;
            Console.WriteLine($"{(pass ? "PASS" : "FAIL")} median p95 {candidate}={a:F2}ms vs {reference}={b:F2}ms; threshold={limit:F2}ms.");
        }
    }

    private sealed class CleanupResult { public int Deleted { get; set; } public int Remaining { get; set; } }

    private sealed class Host : IDisposable
    {
        private readonly WebApplication app;
        public HttpClient Client { get; }
        public Host(Assembly assembly, object auth, object rag, IConfiguration config)
        {
            var builder = WebApplication.CreateBuilder(); builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddControllers().ConfigureApplicationPartManager(m => { m.ApplicationParts.Clear(); m.ApplicationParts.Add(new AssemblyPart(assembly)); }).AddControllersAsServices();
            builder.Services.AddSingleton(auth.GetType(), auth); builder.Services.AddSingleton(rag.GetType(), rag);
            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt:Key"]!));
            builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o => o.TokenValidationParameters = new() { ValidIssuer = config["Jwt:Issuer"], ValidAudience = config["Jwt:Audience"], IssuerSigningKey = key, ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true, ValidateIssuerSigningKey = true });
            builder.Services.AddAuthorization(RagTurnnoAccessPolicy.Configure);
            app = builder.Build(); app.UseAuthentication(); app.UseAuthorization(); app.MapControllers(); app.StartAsync().GetAwaiter().GetResult();
            Client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()), Timeout = TimeSpan.FromSeconds(30) };
            var token = new JwtSecurityToken(config["Jwt:Issuer"], config["Jwt:Audience"], new[] { new Claim("applicationCode", "TURNNO"), new Claim("applicationId", "9CEDF724-D6FE-F011-832E-0022487BBE5D") }, expires: DateTime.UtcNow.AddMinutes(25), signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
            Client.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        }
        public void Dispose() { Client.Dispose(); app.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
    }
}
