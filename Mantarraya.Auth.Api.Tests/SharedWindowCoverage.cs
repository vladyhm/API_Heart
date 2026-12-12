using Dapper;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.SqlClient;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

// Ventana explícita: detener nuevas operaciones antes del límite; limpieza siempre propia.
internal static class SharedWindowCoverage
{
    internal static async Task<int> RunAsync(string root, string environment, DateTimeOffset deadline)
    {
        void Gate() { if (DateTimeOffset.UtcNow >= deadline.AddSeconds(-30)) throw new TimeoutException("Ventana agotada; limpiar sin iniciar más pruebas."); }
        Gate();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = Path.GetFullPath(root), EnvironmentName = environment, ApplicationName = typeof(AuthRepository).Assembly.GetName().Name });
        var provider = new AzureKeyVaultSecretProvider(builder.Configuration);
        var raw = await provider.GetSecretAsync("sql-default-connection");
        var target = new SqlConnectionStringBuilder(raw);
        if (target.DataSource != "tcp:sql-mantarraya.database.windows.net,1433" || target.InitialCatalog != "MarVirtualDb") throw new InvalidOperationException("Destino no autorizado.");
        await using var sql = new SqlConnection(raw); await sql.OpenAsync();
        if (await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.triggers WHERE is_disabled=0 AND (parent_class=0 OR parent_id=OBJECT_ID('TURNNO.Employees'))") != 0) throw new InvalidOperationException("Trigger preexistente requiere revisión.");
        var tag = "SPECVENTANA" + string.Concat(Guid.NewGuid().ToString("N").Select(c => (char)('A' + (c % 26))));
        var curps = new List<string>();
        var trigger = "SPEC005_Window_" + Guid.NewGuid().ToString("N");
        var triggerCreated = false;
        using var host = new ApiHttpHarness(employees: new TurnnoEmployeesRepository(provider), biometrics: new TurnnoEmployeeBiometricsRepository(provider));
        try
        {
            var raceCurp = await OwnCurp(); Gate();
            var race = await Task.WhenAll(Post(host, raceCurp), Post(host, raceCurp));
            Check(race.Count(x => x.Code == 0 && x.Status == HttpStatusCode.Created) == 1 && race.Count(x => x.Code == 1 && x.Status == HttpStatusCode.OK) == 1 && race[0].Id == race[1].Id, "Race unique Id/result codes");
            Check(await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM TURNNO.Employees WHERE Curp=@Curp AND FirstName=@Tag", new { Curp = raceCurp, Tag = tag }) == 1, "Race one row");
            Check(await sql.ExecuteScalarAsync<string>("SELECT Phone FROM TURNNO.Employees WHERE Curp=@Curp AND FirstName=@Tag", new { Curp = raceCurp, Tag = tag }) == "0123456789", "Race posterior phone");
            Console.WriteLine("PASS SQL two concurrent HTTP registrations: one new, one duplicate, same Id, one row and posterior phone.");

            var failCurp = await OwnCurp(); Gate();
            // Nombres y CURP generados por el arnés: trigger solo falla ante ese dato propio.
            await sql.ExecuteAsync($"CREATE TRIGGER TURNNO.[{trigger}] ON TURNNO.Employees AFTER INSERT AS BEGIN SET NOCOUNT ON; IF EXISTS(SELECT 1 FROM inserted WHERE Curp='{failCurp}' AND FirstName='{tag}') THROW 51000,'SPEC005 synthetic own row only',1; END;");
            triggerCreated = true;
            var failed = await Post(host, failCurp);
            Check(failed.Status == HttpStatusCode.InternalServerError && failed.Code == -1 && failed.Id is null, "Failure HTTP500/-1");
            Check(await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM TURNNO.Employees WHERE Curp=@Curp", new { Curp = failCurp }) == 0, "Failure rollback no partial row");
            await sql.ExecuteAsync($"DROP TRIGGER TURNNO.[{trigger}]"); triggerCreated = false;
            Console.WriteLine("PASS guarded own-row SQL failure: HTTP500/resultCode=-1, no partial employee; trigger removed.");

            var flowCurp = await OwnCurp(); Gate();
            using (var flow = DocumentOcrHttpTests.Host("NOMBRE\nPRUEBA\nSINTETICA\nPERSONA", employees: new TurnnoEmployeesRepository(provider)))
            {
                using var ocr = DocumentOcrHttpTests.Post(flow);
                using var body = JsonDocument.Parse(await ocr.Content.ReadAsStringAsync());
                Check(body.RootElement.GetProperty("requiereRevision").GetBoolean(), "Partial OCR review");
                using var incomplete = await flow.Client.PostAsJsonAsync("/api/rag-turnno/register-employee", new { nombre = tag, primerApellido = "PRUEBA", curp = flowCurp });
                Check(incomplete.StatusCode == HttpStatusCode.BadRequest, "Incomplete rejects");
                using var incompleteBody = JsonDocument.Parse(await incomplete.Content.ReadAsStringAsync());
                Check(incompleteBody.RootElement.GetProperty("resultCode").GetInt32() == 2, "Incomplete resultCode2");
                Check(await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM TURNNO.Employees WHERE Curp=@Curp", new { Curp = flowCurp }) == 0, "Incomplete SQL no row");
                var complete = await Post(flow, flowCurp);
                Check(complete.Code == 0 && complete.Status == HttpStatusCode.Created, "Complete accepted");
                Check(await sql.ExecuteScalarAsync<string>("SELECT Phone FROM TURNNO.Employees WHERE EmployeeId=@Id AND Curp=@Curp AND FirstName=@Tag", new { complete.Id, Curp = flowCurp, Tag = tag }) == "0123456789", "Complete posterior phone");
                Console.WriteLine("PASS partial OCR simulated -> HTTP400/2 + SQL no row -> completed synthetic identity HTTP201/0 + SQL posterior phone.");
            }

            var id = race[0].Id!.Value;
            var getP95 = new List<double>(); var postP95 = new List<double>();
            for (var series = 0; series < 3; series++)
            {
                var gets = new List<double>(); var posts = new List<double>();
                for (var i = 0; i < 220; i++)
                {
                    Gate();
                    foreach (var usePost in series % 2 == 0 ? new[] { false, true } : new[] { true, false })
                    {
                        var timer = Stopwatch.StartNew();
                        using var response = usePost ? host.Post(JsonSerializer.Serialize(new { employeeId = id })) : await host.Client.GetAsync($"/api/rag-turnno/employees/{id}/biometric-status");
                        Check(response.StatusCode == HttpStatusCode.OK, "Performance unexpected HTTP");
                        if (i >= 20) (usePost ? posts : gets).Add(timer.Elapsed.TotalMilliseconds);
                    }
                }
                getP95.Add(P95(gets)); postP95.Add(P95(posts));
                Console.WriteLine($"PERF real SQL series={series + 1}; samples=200 each; warmup=20 each; concurrency=1; GET p95Ms={getP95[^1]:F2}; POST p95Ms={postP95[^1]:F2}.");
            }
            var baseline = getP95.Order().ElementAt(1); var candidate = postP95.Order().ElementAt(1); var threshold = baseline + Math.Max(.2 * baseline, 20);
            Check(candidate <= threshold, "POST versus current GET performance threshold");
            Console.WriteLine($"PASS current POST vs GET median p95; GET={baseline:F2}ms POST={candidate:F2}ms threshold={threshold:F2}ms. Historical baseline/login performance NOT measured.");
        }
        finally
        {
            if (triggerCreated) await sql.ExecuteAsync($"DROP TRIGGER TURNNO.[{trigger}]");
            foreach (var curp in curps)
            {
                var deleted = await sql.ExecuteAsync("DELETE FROM TURNNO.Employees WHERE Curp=@Curp AND FirstName=@Tag AND FirstLastName='PRUEBA'", new { Curp = curp, Tag = tag });
                Check(await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM TURNNO.Employees WHERE Curp=@Curp AND FirstName=@Tag", new { Curp = curp, Tag = tag }) == 0, "Cleanup own rows");
                Console.WriteLine($"PASS exact own-row cleanup; deleted={deleted}.");
            }
            Check(await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.triggers WHERE name=@Name AND OBJECT_SCHEMA_NAME(object_id)='TURNNO'", new { Name = trigger }) == 0, "Temporary trigger absent");
            Console.WriteLine("PASS cleanup verified; no preexisting employee touched; window end respected for starting tests.");
        }
        return 0;
        async Task<string> OwnCurp()
        {
            const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
            var curp = $"ZZ{alphabet[Random.Shared.Next(26)]}{alphabet[Random.Shared.Next(26)]}900101HZZZZZ{Random.Shared.Next(100):00}";
            if (await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM TURNNO.Employees WHERE Curp=@Curp", new { Curp = curp }) != 0) throw new InvalidOperationException("Synthetic collision; stop.");
            curps.Add(curp); return curp;
        }
        async Task<(HttpStatusCode Status, int Code, long? Id)> Post(ApiHttpHarness api, string curp)
        {
            Gate(); using var response = await api.Client.PostAsJsonAsync("/api/rag-turnno/register-employee", new { nombre = tag, primerApellido = "PRUEBA", curp, fechaNacimiento = "1990-01-01", telefono = "(012) 345-6789" });
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var value = body.RootElement.GetProperty("employeeId");
            return (response.StatusCode, body.RootElement.GetProperty("resultCode").GetInt32(), value.ValueKind == JsonValueKind.Null ? null : value.GetInt64());
        }
    }
    private static double P95(List<double> values) => values.Order().ElementAt((int)Math.Ceiling(values.Count * .95) - 1);
    private static void Check(bool condition, string label) { if (!condition) throw new InvalidOperationException(label); }
}
