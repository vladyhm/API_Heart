using Dapper;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using System.Diagnostics;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Modo opt-in para Azure: entradas sensibles solo por stdin, respuestas nunca persistidas.
internal static class AzureSmokeValidation
{
    internal sealed record Corpus(string Path, string Type, Dictionary<string, string?> Expected, bool AcceptedManualReview = false);
    internal sealed record Input(AuthRealHttpIntegration.Input[] Accounts, Corpus[] Images, bool OcrOnly = false);
    private sealed record OwnSession(Guid UserId, Guid ApplicationId, byte[] Hash);
    internal static async Task<int> RunAsync(string root, string environment, string endpoint, DateTimeOffset deadline)
    {
        const string approvedHost = "mantarraya-auth-api-test-h0h3aqepcjfpg5gv.canadacentral-01.azurewebsites.net";
        var uri = new Uri(endpoint);
        if (uri.Scheme != "https" || uri.Host != approvedHost) throw new InvalidOperationException("Destino Azure no autorizado.");
        var input = JsonSerializer.Deserialize<Input>(await Console.In.ReadToEndAsync(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        if (input.Accounts.Length != 2 || !input.Accounts.Select(a => a.ApplicationCode).Order().SequenceEqual(new[] { "TPREFACCIONES", "TURNNO" }))
            throw new InvalidOperationException("Aplicaciones no autorizadas.");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = Path.GetFullPath(root), EnvironmentName = environment, ApplicationName = typeof(AuthRepository).Assembly.GetName().Name });
        var config = builder.Configuration;
        var authRaw = config.GetConnectionString("DefaultConnection")!;
        var turnnoRaw = await new AzureKeyVaultSecretProvider(config).GetSecretAsync("sql-default-connection");
        CheckTarget(authRaw); CheckTarget(turnnoRaw);
        await using var authSql = new SqlConnection(authRaw);
        await using var turnnoSql = new SqlConnection(turnnoRaw);
        await authSql.OpenAsync(); await turnnoSql.OpenAsync();
        Check(await authSql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.triggers WHERE is_disabled=0 AND parent_id IN (OBJECT_ID('security.Users'),OBJECT_ID('security.RefreshTokens'))") == 0, "Preflight triggers security");
        Check(await turnnoSql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.triggers WHERE is_disabled=0 AND parent_id=OBJECT_ID('TURNNO.Employees')") == 0, "Preflight triggers TURNNO");
        Check(await turnnoSql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID('TURNNO.Employees') AND name='Phone'") == 1, "Phone existente; sin migraciones");
        Console.WriteLine("PASS destinos SQL confirmados: sql-mantarraya / MarVirtualDb; security producción y TURNNO TEST según solicitante; sin DDL.");
        var repo = new AuthRepository(config);
        var prior = new Dictionary<Guid, HashSet<Guid>>();
        var own = new List<OwnSession>();
        var identities = new Dictionary<string, (Guid UserId, Guid AppId, List<string> Roles)>();
        foreach (var account in input.Accounts)
        {
            var appId = (await repo.ResolveApplicationIdAsync(account.ApplicationCode))!.Value;
            var (user, roles) = await repo.GetUserWithRolesAsync(account.UserName, appId);
            Check(user is not null, "Pertenencia real existente");
            identities[account.ApplicationCode] = (user!.Id, appId, roles);
            prior[user.Id] = (await authSql.QueryAsync<Guid>("SELECT Id FROM security.RefreshTokens WHERE UserId=@UserId", new { UserId = user.Id })).ToHashSet();
        }
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = uri, Timeout = TimeSpan.FromSeconds(45) };
        var tag = "SPEC005AZ" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        var curp = "ZZZZ900101HZZZZZ" + Random.Shared.Next(10, 100);
        long employeeId = 0;
        var failures = 0;
        try
        {
            using (var denied = await client.PostAsJsonAsync("/api/rag-turnno/employees/biometric-status", new { employeeId = 1 }))
                Check(denied.StatusCode == HttpStatusCode.Unauthorized, "RAG sin token 401");
            foreach (var account in input.OcrOnly ? input.Accounts.Where(a => a.ApplicationCode == "TURNNO") : input.Accounts)
            {
                Guard();
                var identity = identities[account.ApplicationCode];
                using var login = await client.PostAsJsonAsync("/api/Auth/login", account);
                Check(login.StatusCode == HttpStatusCode.OK, account.ApplicationCode + " login HTTP " + (int)login.StatusCode);
                using var body = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
                var refresh = body.RootElement.GetProperty("refreshToken").GetString()!;
                await Track(refresh, identity.UserId, identity.AppId);
                var access = body.RootElement.GetProperty("accessToken").GetString()!;
                ValidateClaims(access, account.ApplicationCode, identity.AppId, identity.Roles);
                Check(body.RootElement.GetProperty("applicationCode").GetString() == account.ApplicationCode, "Código respuesta");
                Console.WriteLine($"PASS Azure {account.ApplicationCode}: login 200, claims/roles y sesión SQL asociados a aplicación.");
                using var cross = await Refresh(refresh, account.ApplicationCode == "TURNNO" ? "TPREFACCIONES" : "TURNNO");
                Check(cross.StatusCode == HttpStatusCode.Unauthorized, "Refresh cruzado 401");
                Check((await repo.GetRefreshTokenAsync(Hash(refresh), identity.AppId))!.RevokedAt is null, "Sesión original preservada");
                using var rotated = await Refresh(refresh, account.ApplicationCode);
                Check(rotated.StatusCode == HttpStatusCode.OK, "Refresh propio 200");
                using var next = JsonDocument.Parse(await rotated.Content.ReadAsStringAsync());
                var nextRefresh = next.RootElement.GetProperty("refreshToken").GetString()!;
                await Track(nextRefresh, identity.UserId, identity.AppId);
                ValidateClaims(next.RootElement.GetProperty("accessToken").GetString()!, account.ApplicationCode, identity.AppId, identity.Roles);
                using var replay = await Refresh(refresh, account.ApplicationCode);
                Check(replay.StatusCode == HttpStatusCode.Unauthorized, "Replay 401");
                client.DefaultRequestHeaders.Authorization = new("Bearer", access);
                using var boundary = await client.PostAsJsonAsync("/api/rag-turnno/employees/biometric-status", new { employeeId = 0 });
                Check(boundary.StatusCode == (account.ApplicationCode == "TURNNO" ? HttpStatusCode.BadRequest : HttpStatusCode.Forbidden), "Aislamiento RAG");
                Console.WriteLine($"PASS Azure {account.ApplicationCode}: refresh 200, cruzado/replay 401, RAG {(int)boundary.StatusCode}.");
                if (account.ApplicationCode == "TURNNO")
                {
                    if (!input.OcrOnly)
                    {
                    Guard();
                    Check(await turnnoSql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM TURNNO.Employees WHERE Curp=@Curp", new { Curp = curp }) == 0, "CURP sintética sin colisión");
                    using var registered = await Register("(012) 345-6789");
                    Check(registered.StatusCode == HttpStatusCode.Created, "Alta Azure HTTP " + (int)registered.StatusCode);
                    using var registeredJson = JsonDocument.Parse(await registered.Content.ReadAsStringAsync());
                    Check(registeredJson.RootElement.GetProperty("resultCode").GetInt32() == 0, "Alta resultCode 0");
                    employeeId = registeredJson.RootElement.GetProperty("employeeId").GetInt64();
                    Check(await ReadPhone() == "0123456789", "Lectura posterior teléfono/cero inicial");
                    foreach (var phone in new string?[] { "9999999999", null, "" })
                    {
                        using var duplicate = await Register(phone);
                        using var duplicateJson = JsonDocument.Parse(await duplicate.Content.ReadAsStringAsync());
                        Check(duplicate.StatusCode == HttpStatusCode.OK && duplicateJson.RootElement.GetProperty("resultCode").GetInt32() == 1 && duplicateJson.RootElement.GetProperty("employeeId").GetInt64() == employeeId, "Duplicado conserva identificador");
                        Check(await ReadPhone() == "0123456789", "Duplicado preserva teléfono");
                    }
                    Console.WriteLine("PASS Azure alta 201/0, lectura SQL teléfono normalizado con cero inicial y tres duplicados 200/1 preservan dato.");
                    using var invalidPhone = await Register("---()");
                    using var invalidJson = JsonDocument.Parse(await invalidPhone.Content.ReadAsStringAsync());
                    Check(invalidPhone.StatusCode == HttpStatusCode.BadRequest && invalidJson.RootElement.GetProperty("resultCode").GetInt32() == 2, "Teléfono separadores inválido 400/2");
                    using var badType = await client.PostAsJsonAsync("/api/rag-turnno/register-employee", new { telefono = 123 });
                    using var badTypeJson = JsonDocument.Parse(await badType.Content.ReadAsStringAsync());
                    Check(badType.StatusCode == HttpStatusCode.BadRequest && badTypeJson.RootElement.GetProperty("resultCode").GetInt32() == 2, "Tipo JSON teléfono 400/2");
                    using var get = await client.GetAsync($"/api/rag-turnno/employees/{employeeId}/biometric-status");
                    using var post = await client.PostAsJsonAsync("/api/rag-turnno/employees/biometric-status", new { employeeId });
                    Check(get.StatusCode == HttpStatusCode.OK && post.StatusCode == HttpStatusCode.OK && await get.Content.ReadAsStringAsync() == await post.Content.ReadAsStringAsync(), "GET/POST respuesta idéntica");
                    using var statusJson = JsonDocument.Parse(await post.Content.ReadAsStringAsync());
                    Check(statusJson.RootElement.GetProperty("status").GetString() == "NONE" && statusJson.RootElement.GetProperty("canEnroll").GetBoolean(), "Estado sin enrolamiento");
                    using var absent = await client.PostAsJsonAsync("/api/rag-turnno/employees/biometric-status", new { employeeId = long.MaxValue });
                    Check(absent.StatusCode == HttpStatusCode.NotFound, "Empleado inexistente 404");
                    using var malformed = await client.PostAsync("/api/rag-turnno/employees/biometric-status", new StringContent("{", Encoding.UTF8, "application/json"));
                    Check(malformed.StatusCode == HttpStatusCode.BadRequest, "JSON inválido 400");
                    Console.WriteLine("PASS Azure teléfono inválido/tipo JSON 400/2; biometría GET/POST 200 idénticos NONE/canEnroll, inexistente 404 y JSON inválido 400.");
                    }
                    foreach (var image in input.Images)
                    {
                        Guard();
                        try
                        {
                            using var multipart = new MultipartFormDataContent();
                            using var stream = File.OpenRead(image.Path);
                            var content = new StreamContent(stream); content.Headers.ContentType = new("image/jpeg");
                            multipart.Add(content, "image", "reference.jpg");
                            if (image.Type != "INE") multipart.Add(new StringContent(image.Type), "tipoDocumento");
                            var watch = Stopwatch.StartNew();
                            using var result = await client.PostAsync("/api/rag-turnno/ocr-ine", multipart); watch.Stop();
                            Check(result.StatusCode == HttpStatusCode.OK, "OCR " + image.Type + " HTTP " + (int)result.StatusCode);
                            using var resultJson = JsonDocument.Parse(await result.Content.ReadAsStringAsync());
                            var r = resultJson.RootElement;
                            var mismatches = image.Expected.Where(kv => !r.TryGetProperty(kv.Key, out var field) || (field.ValueKind == JsonValueKind.Null ? null : field.GetString()) != kv.Value).Select(kv => kv.Key).ToArray();
                            var manual = r.GetProperty("requiereRevision").GetBoolean();
                            Console.WriteLine($"OCR Azure {image.Type}: HTTP 200; elapsedMs={watch.ElapsedMilliseconds}; state={r.GetProperty("estadoDocumento").GetString()}; review={manual}; mismatchedFields={string.Join(',', mismatches)}; values suppressed.");
                            foreach (var field in r.GetProperty("estadoCampos").EnumerateObject())
                                Console.WriteLine($"fieldState {field.Name}={field.Value.GetString()}.");
                            foreach (var field in mismatches)
                            {
                                var actual = r.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                                var expected = image.Expected[field];
                                var indices = actual is not null && expected is not null && actual.Length == expected.Length
                                    ? string.Join(',', Enumerable.Range(0, actual.Length).Where(i => actual[i] != expected[i])) : "length-or-null";
                                Console.WriteLine($"Mismatch diagnostic field={field}; differingIndices={indices}; character values suppressed.");
                            }
                            if (image.Type == LicenseOcrParsers.Guerrero)
                                Check(manual && r.GetProperty("nombre").ValueKind == JsonValueKind.Null && r.GetProperty("primerApellido").ValueKind == JsonValueKind.Null, "Guerrero revisión/sin separación");
                            if (image.Type == LicenseOcrParsers.Michoacan)
                                Check(r.GetProperty("fechaVencimiento").ValueKind == JsonValueKind.Null && r.GetProperty("vigenciaTipo").GetString() == "PERMANENTE", "Permanente sin fecha ficticia");
                            if (mismatches.Length > 0 && !(image.AcceptedManualReview && manual)) throw new InvalidOperationException("Transcripción OCR no coincide");
                            Console.WriteLine(mismatches.Length == 0 ? "PASS transcripción visual OCR." : "LIMITACIÓN ACEPTADA: extracción incorrecta exige corrección manual; no afirmar exactitud.");
                        }
                        catch (Exception e) { failures++; Console.WriteLine($"FAIL OCR {image.Type}: {e.GetType().Name}; detalles sensibles omitidos."); }
                    }
                }
                client.DefaultRequestHeaders.Authorization = null;
                using var logout = await client.PostAsJsonAsync("/api/Auth/logout", new { refreshToken = nextRefresh, applicationCode = account.ApplicationCode });
                Check(logout.StatusCode == HttpStatusCode.OK, "Logout 200");
                using var afterLogout = await Refresh(nextRefresh, account.ApplicationCode);
                Check(afterLogout.StatusCode == HttpStatusCode.Unauthorized, "Refresh tras logout 401");
                Console.WriteLine($"PASS Azure {account.ApplicationCode}: logout 200 y refresh posterior 401.");
            }
        }
        catch (Exception e) { failures++; Console.WriteLine($"FAIL Azure smoke: {e.GetType().Name}; assertion={SafeLabel(e)}; respuestas/secretos omitidos."); }
        finally
        {
            // Buscar exclusivamente el marcador propio, incluso si hubo alta con respuesta perdida.
            var deletedEmployees = await turnnoSql.ExecuteAsync("DELETE FROM TURNNO.Employees WHERE Curp=@Curp AND FirstName=@Tag AND FirstLastName='PRUEBA'", new { Curp = curp, Tag = tag });
            Check(await turnnoSql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM TURNNO.Employees WHERE Curp=@Curp AND FirstName=@Tag", new { Curp = curp, Tag = tag }) == 0, "Limpieza empleado propio");
            Console.WriteLine($"PASS limpieza TURNNO empleados propios={deletedEmployees}; ningún dato preexistente eliminado.");
            foreach (var session in own)
            {
                var deleted = await authSql.ExecuteAsync("DELETE FROM security.RefreshTokens WHERE UserId=@UserId AND ApplicationId=@ApplicationId AND TokenHash=@Hash", session);
                Check(await authSql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM security.RefreshTokens WHERE UserId=@UserId AND ApplicationId=@ApplicationId AND TokenHash=@Hash", session) == 0, "Limpieza sesión propia");
                Console.WriteLine($"PASS limpieza sesión propia filas={deleted}.");
            }
            foreach (var (userId, baseline) in prior)
            {
                var after = (await authSql.QueryAsync<Guid>("SELECT Id FROM security.RefreshTokens WHERE UserId=@UserId", new { UserId = userId })).ToHashSet();
                Check(baseline.IsSubsetOf(after), "Sesiones preexistentes intactas");
            }
            Console.WriteLine("PASS sesiones preexistentes intactas; LastLoginAt conserva auditoría normal. Sin DDL/carga/concurrencia.");
        }
        Console.WriteLine($"Azure smoke completedUTC={DateTimeOffset.UtcNow:O}; failures={failures}.");
        return failures == 0 ? 0 : 2;
        void Guard() { if (DateTimeOffset.UtcNow >= deadline.AddMinutes(-2)) throw new TimeoutException("Reserva de limpieza antes de fin de ventana"); }
        Task<HttpResponseMessage> Refresh(string token, string code) { Guard(); return client.PostAsJsonAsync("/api/Auth/refresh", new { refreshToken = token, applicationCode = code }); }
        Task<HttpResponseMessage> Register(string? phone) { Guard(); return client.PostAsJsonAsync("/api/rag-turnno/register-employee", new { nombre = tag, primerApellido = "PRUEBA", curp, fechaNacimiento = "1990-01-01", telefono = phone }); }
        Task<string?> ReadPhone() => turnnoSql.QuerySingleAsync<string?>("SELECT Phone FROM TURNNO.Employees WHERE EmployeeId=@Id AND Curp=@Curp AND FirstName=@Tag", new { Id = employeeId, Curp = curp, Tag = tag });
        async Task Track(string token, Guid userId, Guid appId)
        {
            var hash = Hash(token);
            var ids = (await authSql.QueryAsync<Guid>("SELECT Id FROM security.RefreshTokens WHERE UserId=@UserId AND ApplicationId=@ApplicationId AND TokenHash=@Hash", new { UserId = userId, ApplicationId = appId, Hash = hash })).ToArray();
            Check(ids.Length == 1 && !prior[userId].Contains(ids[0]), "Sesión recién creada y propia");
            own.Add(new(userId, appId, hash));
        }
    }
    private static void ValidateClaims(string access, string code, Guid id, List<string> roles)
    {
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(access);
        Check(jwt.Claims.Single(c => c.Type == "applicationCode").Value == code && Guid.Parse(jwt.Claims.Single(c => c.Type == "applicationId").Value) == id, "JWT aplicación correcta");
        Check(jwt.Claims.Where(c => c.Type == "role" || c.Type == System.Security.Claims.ClaimTypes.Role).Select(c => c.Value).Order().SequenceEqual(roles.Order()), "JWT roles correctos");
    }
    private static void CheckTarget(string raw)
    {
        var t = new SqlConnectionStringBuilder(raw);
        Check(t.DataSource == "tcp:sql-mantarraya.database.windows.net,1433" && t.InitialCatalog == "MarVirtualDb" && t.UserID == "sqladmin", "Destino/identidad SQL autorizados");
    }
    private static string SafeLabel(Exception e) => e is InvalidOperationException or TimeoutException ? e.Message : "detalles omitidos";
    private static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
    private static void Check(bool value, string label) { if (!value) throw new InvalidOperationException(label); }
}
