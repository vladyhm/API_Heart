using Dapper;
using Mantarraya.Auth.Api.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

internal static class AuthSessionPreflight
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
            if (target.DataSource != "tcp:sql-mantarraya.database.windows.net,1433" || target.InitialCatalog != "MarVirtualDb")
                return 2;
            await using var sql = new SqlConnection(raw);
            await sql.OpenAsync();
            foreach (var name in new[] { "Auth_LogLogin", "Auth_SaveRefreshToken", "Auth_RevokeRefreshToken" })
            {
                var definition = await sql.ExecuteScalarAsync<string>("SELECT OBJECT_DEFINITION(OBJECT_ID(@Name))", new { Name = "security." + name });
                Console.WriteLine($"Definition {name}: {definition}");
            }
            var columns = await sql.QueryAsync("""
                SELECT OBJECT_NAME(c.object_id) AS TableName,c.name AS ColumnName,TYPE_NAME(c.user_type_id) AS TypeName,c.is_identity
                FROM sys.columns c WHERE OBJECT_SCHEMA_NAME(c.object_id)='security' AND
                OBJECT_NAME(c.object_id) IN ('RefreshTokens','Users','LoginLogs','UserLogins');
                """);
            foreach (var row in columns) Console.WriteLine(string.Join("|", ((IDictionary<string, object>)row).Values));
            return 0;
        }
        catch (Exception exception)
        {
            Console.WriteLine($"Preflight stopped: {exception.GetType().Name}; details suppressed.");
            return 2;
        }
    }
}
