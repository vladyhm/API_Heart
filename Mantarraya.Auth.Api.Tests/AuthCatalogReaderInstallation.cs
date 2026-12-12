using Dapper;
using Mantarraya.Auth.Api.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using System.Data;
using System.Text.RegularExpressions;

// Autorización puntual: crear únicamente el lector de catálogo; no sesiones ni permisos.
internal static class AuthCatalogReaderInstallation
{
    internal static async Task<int> RunAsync(string root, string environment)
    {
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ContentRootPath = Path.GetFullPath(root), EnvironmentName = environment,
                ApplicationName = typeof(AuthRepository).Assembly.GetName().Name
            });
            var raw = builder.Configuration.GetConnectionString("DefaultConnection");
            var target = new SqlConnectionStringBuilder(raw);
            if (target.DataSource != "tcp:sql-mantarraya.database.windows.net,1433" || target.InitialCatalog != "MarVirtualDb"
                || !target.UserID.Equals("sqladmin", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Destino o identidad distintos de los autorizados.");
            Console.WriteLine("AUTH: sql-mantarraya.database.windows.net / MarVirtualDb; sqladmin confirmed; security production explicitly authorized for this procedure only.");
            await using var sql = new SqlConnection(raw);
            await sql.OpenAsync();
            if (await sql.ExecuteScalarAsync<int>("SELECT HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','VIEW DEFINITION')") != 1)
                throw new InvalidOperationException("Falta visibilidad para preflight.");
            if (await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.triggers WHERE parent_class=0 AND is_disabled=0") != 0)
                throw new InvalidOperationException("Triggers DDL activos: revisar antes de crear.");
            if (await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID('security.Applications') AND ((name='Id' AND system_type_id=TYPE_ID('uniqueidentifier')) OR (name='Code' AND system_type_id=TYPE_ID('nvarchar') AND max_length=100) OR (name='IsActive' AND system_type_id=TYPE_ID('bit')))") != 3)
                throw new InvalidOperationException("Contrato del catálogo distinto del revisado.");
            var existing = await sql.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.objects WHERE schema_id=SCHEMA_ID('security') AND name='Auth_GetApplicationCodeById'");
            var script = await File.ReadAllTextAsync(Path.Combine(root, "..", "DataBase", "security", "AuthApplicationCatalog.sql"));
            var batches = Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            var definition = batches.Single(b => b.Contains("CREATE OR ALTER PROCEDURE", StringComparison.Ordinal));
            if (existing == 0)
            {
                await using var transaction = await sql.BeginTransactionAsync();
                foreach (var batch in batches)
                    if (!string.IsNullOrWhiteSpace(batch))
                        await sql.ExecuteAsync(batch.Replace("CREATE OR ALTER PROCEDURE", "CREATE PROCEDURE"), transaction: transaction);
                await transaction.CommitAsync();
                Console.WriteLine("PASS created security.Auth_GetApplicationCodeById; no existing object overwritten.");
            }
            else Console.WriteLine("Existing object: verify only; no ALTER issued.");
            var actual = await sql.ExecuteScalarAsync<string>("SELECT OBJECT_DEFINITION(OBJECT_ID('security.Auth_GetApplicationCodeById'))");
            string Normalize(string text) => Regex.Replace(text.Replace("CREATE OR ALTER PROCEDURE", "CREATE PROCEDURE"), @"\s+", " ").Trim();
            if (actual is null || Normalize(actual) != Normalize(definition))
                throw new InvalidOperationException("Definición distinta del contrato preparado; no ejecutar.");
            Console.WriteLine("PASS persisted definition matches reviewed read-only procedure.");
            var execute = await sql.ExecuteScalarAsync<int>("SELECT HAS_PERMS_BY_NAME('security.Auth_GetApplicationCodeById','OBJECT','EXECUTE')");
            Console.WriteLine($"sqladmin effective EXECUTE={execute}; no permissions granted.");
            if (execute != 1) return 2;
            foreach (var item in new[]
            {
                (Id: Guid.Parse("9CEDF724-D6FE-F011-832E-0022487BBE5D"), Code: "TURNNO"),
                (Id: Guid.Parse("BF3272BB-B4FF-F011-8330-000D3A6CF769"), Code: "TPREFACCIONES")
            })
            {
                var code = await sql.QuerySingleOrDefaultAsync<string>("security.Auth_GetApplicationCodeById", new { ApplicationId = item.Id }, commandType: CommandType.StoredProcedure);
                if (code != item.Code) throw new InvalidOperationException("Código de catálogo distinto del aprobado.");
                Console.WriteLine($"PASS approved application lookup: {code}.");
            }
            var missing = await sql.QuerySingleOrDefaultAsync<string>("security.Auth_GetApplicationCodeById", new { ApplicationId = Guid.Empty }, commandType: CommandType.StoredProcedure);
            if (missing is not null) throw new InvalidOperationException("GUID ausente devolvió código inesperado.");
            Console.WriteLine("PASS unknown GUID returns no application; no catalog/session writes.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.WriteLine($"Installation/verification stopped: {exception.GetType().Name}; details suppressed.");
            if (exception is SqlException sql) Console.WriteLine($"SQL number={sql.Number}; state={sql.State}.");
            return 2;
        }
    }
}
