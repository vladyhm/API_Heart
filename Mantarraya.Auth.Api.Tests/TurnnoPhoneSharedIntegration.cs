using Dapper;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.SqlClient;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

// Opt-in autorizado únicamente para TURNNO TEST en el destino confirmado.
internal static class TurnnoPhoneSharedIntegration
{
    internal static async Task RunAsync(string root, string environment)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = Path.GetFullPath(root), EnvironmentName = environment,
            ApplicationName = typeof(AuthRepository).Assembly.GetName().Name
        });
        var provider = new AzureKeyVaultSecretProvider(builder.Configuration);
        var raw = await provider.GetSecretAsync("sql-default-connection");
        var target = new SqlConnectionStringBuilder(raw);
        if (target.DataSource != "tcp:sql-mantarraya.database.windows.net,1433" || target.InitialCatalog != "MarVirtualDb")
            throw new InvalidOperationException("Destino diferente del autorizado.");
        await using var sql = new SqlConnection(raw);
        await sql.OpenAsync();
        var unsafeTriggers = await sql.ExecuteScalarAsync<int>("""
            SELECT COUNT(*) FROM sys.triggers
            WHERE is_disabled=0 AND (parent_class=0 OR parent_id=OBJECT_ID('TURNNO.Employees'));
            """);
        if (unsafeTriggers != 0) throw new InvalidOperationException("Triggers requieren revisión adicional; detener sin escrituras.");
        var phoneExists = await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID('TURNNO.Employees') AND name='Phone'");
        if (phoneExists != 0) throw new InvalidOperationException("Phone ya existe; revisar estado antes de reaplicar.");
        var migration = await File.ReadAllTextAsync(Path.Combine(root, "..", "DataBase", "TURNNO", "008_SPEC005_EmployeePhone.sql"));
        await using (var transaction = await sql.BeginTransactionAsync())
        {
            foreach (var batch in Regex.Split(migration, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                if (!string.IsNullOrWhiteSpace(batch))
                    await sql.ExecuteAsync(batch, transaction: transaction);
            await transaction.CommitAsync();
        }
        Console.WriteLine("PASS migration 008 applied transactionally to TURNNO only.");
        var created = new List<(long Id, string Curp)>();
        using var api = new ApiHttpHarness(employees: new TurnnoEmployeesRepository(provider));
        try
        {
            foreach (var phone in new string?[] { "(012) 345-6789", null })
            {
                var suffix = Random.Shared.Next(0, 1296);
                const string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
                var curp = $"ZZZZ900101HZZZZZ{alphabet[suffix / 36]}{alphabet[suffix % 36]}";
                if (await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM TURNNO.Employees WHERE Curp=@Curp", new { Curp = curp }) != 0)
                    throw new InvalidOperationException("Colisión sintética; no modificar empleado preexistente.");
                var response = await Post(curp, phone);
                var id = response.Id;
                // El Id devuelto solo se registra como propio tras resultCode=0.
                Check(response.Status == HttpStatusCode.Created && response.Code == 0 && id > 0, "Alta HTTP nueva");
                created.Add((id, curp));
                var expected = phone is null ? null : "0123456789";
                Check(await Read(id, curp) == expected, "Lectura posterior teléfono");
                Console.WriteLine($"PASS HTTP new + posterior read; synthetic EmployeeId={id}; phoneCase={(phone is null ? "null" : "normalized-leading-zero")}.");
                foreach (var duplicatePhone in new string?[] { "9999999999", null, "" })
                {
                    var duplicate = await Post(curp, duplicatePhone);
                    Check(duplicate.Status == HttpStatusCode.OK && duplicate.Code == 1 && duplicate.Id == id, "Duplicado HTTP");
                    Check(await Read(id, curp) == expected, "Duplicado preserva teléfono");
                }
                Console.WriteLine("PASS sequential own duplicate: changed/null/empty phone preserves stored value.");
            }
        }
        finally
        {
            foreach (var item in created)
            {
                var own = new { item.Id, item.Curp };
                var deleted = await sql.ExecuteAsync("DELETE FROM TURNNO.Employees WHERE EmployeeId=@Id AND Curp=@Curp", own);
                Check(deleted == 1, "Limpieza propia por Id/CURP");
                Check(await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM TURNNO.Employees WHERE EmployeeId=@Id AND Curp=@Curp", own) == 0, "Lectura posterior limpieza");
                Console.WriteLine($"PASS cleanup synthetic EmployeeId={item.Id}.");
            }
        }
        async Task<(HttpStatusCode Status, int Code, long Id)> Post(string curp, string? phone)
        {
            using var response = await api.Client.PostAsJsonAsync("/api/rag-turnno/register-employee", new
            { nombre = "SPEC005SINTETICA", primerApellido = "PRUEBA", curp, fechaNacimiento = "1990-01-01", telefono = phone });
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return (response.StatusCode, json.RootElement.GetProperty("resultCode").GetInt32(),
                json.RootElement.GetProperty("employeeId").GetInt64());
        }
        Task<string?> Read(long id, string curp) => sql.QuerySingleAsync<string?>(
            "SELECT Phone FROM TURNNO.Employees WHERE EmployeeId=@Id AND Curp=@Curp", new { Id = id, Curp = curp });
    }
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException($"Shared integration failed: {label}.");
    }
}
