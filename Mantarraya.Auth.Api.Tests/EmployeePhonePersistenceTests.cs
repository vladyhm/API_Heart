using Dapper;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.Data.SqlClient;

// Opt-in, base local desechable previamente preparada; nunca MarVirtualDb.
// No se registra en el arnés habitual ni se ejecuta por compilar.
internal static class EmployeePhonePersistenceTests
{
    internal static async Task RunAsync()
    {
        var raw = Environment.GetEnvironmentVariable("SPEC005_ISOLATED_SQL_CONNECTION")
            ?? throw new InvalidOperationException("Falta conexión aislada; no se ejecutó SQL.");
        var builder = new SqlConnectionStringBuilder(raw);
        var local = builder.DataSource.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            builder.DataSource.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
            builder.DataSource.StartsWith(@"(localdb)\", StringComparison.OrdinalIgnoreCase);
        if (!local || !builder.InitialCatalog.StartsWith("SPEC005_", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Solo servidor local y base SPEC005_ desechable; TEST/producción rechazados.");
        await using var connection = new SqlConnection(raw);
        await connection.OpenAsync();
        var repository = new TurnnoEmployeesRepository(new Secrets(raw));
        var curps = new[] { "ZZZZ900101HZZZZZ00", "ZZZZ900101HZZZZZ01", "ZZZZ900101HZZZZZ02", "ZZZZ900101HZZZZZ03" };
        if (await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM TURNNO.Employees WHERE Curp IN @Curps", new { Curps = curps }) != 0)
            throw new InvalidOperationException("El fixture ya existe; usar base desechable limpia.");
        var triggerCreated = false;
        try
        {
            var created = await Register(curps[0], "0123456789");
            Check(created.ResultCode == 0 && created.EmployeeId.HasValue, "Alta nueva falló");
            Check(await Read(created.EmployeeId!.Value) == "0123456789", "Lectura posterior no preserva cero inicial");
            foreach (var phone in new string?[] { "9999999999", "0123456789", null })
            {
                var duplicate = await Register(curps[0], phone);
                Check(duplicate.ResultCode == 1 && duplicate.EmployeeId == created.EmployeeId, "Duplicado no conserva Id");
                Check(await Read(created.EmployeeId.Value) == "0123456789", "Duplicado modificó/borró teléfono");
            }
            var absent = await Register(curps[1], null);
            Check(absent.ResultCode == 0 && await Read(absent.EmployeeId!.Value) is null, "Ausente debe persistir null");
            var race = await Task.WhenAll(Register(curps[2], "0123456789"), Register(curps[2], "0123456789"));
            Check(race.Count(r => r.ResultCode == 0) == 1 && race.Count(r => r.ResultCode == 1) == 1 && race[0].EmployeeId == race[1].EmployeeId, "Carrera no conserva unicidad/Id");
            await connection.ExecuteAsync("""
                CREATE TRIGGER TURNNO.SPEC005_TestRegistrationFailure ON TURNNO.Employees AFTER INSERT AS
                BEGIN
                    IF EXISTS (SELECT 1 FROM inserted WHERE Curp = 'ZZZZ900101HZZZZZ03')
                        THROW 51000, 'Synthetic isolated persistence failure', 1;
                END;
                """);
            triggerCreated = true;
            var failed = await Register(curps[3], "0123456789");
            Check(failed.ResultCode == -1 && failed.EmployeeId is null, "Fallo debe devolver -1 sin Id");
            Check(await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM TURNNO.Employees WHERE Curp=@Curp", new { Curp = curps[3] }) == 0, "Fallo dejó un alta parcial");
            Console.WriteLine("PASS isolated employee phone posterior read, null, duplicate, race and rollback");
        }
        finally
        {
            if (triggerCreated) await connection.ExecuteAsync("DROP TRIGGER TURNNO.SPEC005_TestRegistrationFailure;");
            await connection.ExecuteAsync("DELETE FROM TURNNO.Employees WHERE Curp IN @Curps", new { Curps = curps });
        }
        Task<RegisterEmployeeResponse> Register(string curp, string? phone) => repository.RegisterEmployeeAsync(new()
        { Nombre = "SINTETICA", PrimerApellido = "PRUEBA", Curp = curp, FechaNacimiento = "1990-01-01", Telefono = phone }, new DateOnly(1990, 1, 1), CancellationToken.None);
        Task<string?> Read(long id) => connection.QuerySingleAsync<string?>("SELECT Phone FROM TURNNO.Employees WHERE EmployeeId=@Id", new { Id = id });
    }
    private static void Check(bool value, string message) => EmployeePhoneTests.Check(value, message);
    private sealed class Secrets(string connection) : ISecretProvider
    {
        public Task<string> GetSecretAsync(string name, CancellationToken cancellationToken = default) =>
            name == "sql-default-connection" ? Task.FromResult(connection) : throw new InvalidOperationException("Unexpected secret");
    }
}
