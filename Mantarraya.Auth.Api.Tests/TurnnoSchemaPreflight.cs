using Dapper;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.SqlClient;

// Solo metadatos: sin ejecución de procedimientos de negocio ni escrituras SQL.
internal static class TurnnoSchemaPreflight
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
            var raw = await new AzureKeyVaultSecretProvider(builder.Configuration).GetSecretAsync("sql-default-connection");
            var target = new SqlConnectionStringBuilder(raw);
            if (target.DataSource != "tcp:sql-mantarraya.database.windows.net,1433" || target.InitialCatalog != "MarVirtualDb")
                throw new InvalidOperationException("Destino distinto del confirmado; detener.");
            await using var connection = new SqlConnection(raw);
            await connection.OpenAsync();
            var metadataQuery = """
                SELECT 'visibility' AS Kind, 'database' AS Name,
                    CAST(HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','VIEW DEFINITION') AS nvarchar(max)) AS Detail
                UNION ALL
                SELECT 'permission', permission_name, CAST(NULL AS nvarchar(max))
                FROM fn_my_permissions('TURNNO','SCHEMA')
                UNION ALL
                SELECT 'column', c.name, CONCAT(TYPE_NAME(c.user_type_id),':',c.max_length,':nullable=',c.is_nullable)
                FROM sys.columns c WHERE c.object_id=OBJECT_ID('TURNNO.Employees')
                UNION ALL
                SELECT 'parameter',p.name, CONCAT(TYPE_NAME(p.user_type_id),':',p.max_length)
                FROM sys.parameters p WHERE p.object_id=OBJECT_ID('TURNNO.RegisterEmployee')
                UNION ALL
                SELECT 'module', 'TURNNO.RegisterEmployee', OBJECT_DEFINITION(OBJECT_ID('TURNNO.RegisterEmployee'))
                UNION ALL
                SELECT 'trigger', CONCAT(OBJECT_SCHEMA_NAME(t.object_id),'.',t.name),OBJECT_DEFINITION(t.object_id)
                FROM sys.triggers t WHERE t.parent_id=OBJECT_ID('TURNNO.Employees')
                UNION ALL
                SELECT 'dependency', CONCAT(OBJECT_SCHEMA_NAME(d.referencing_id),'.',OBJECT_NAME(d.referencing_id)),
                    CONCAT(d.referenced_server_name,':',d.referenced_database_name,':',d.referenced_schema_name,'.',d.referenced_entity_name)
                FROM sys.sql_expression_dependencies d
                WHERE d.referencing_id=OBJECT_ID('TURNNO.RegisterEmployee')
                   OR d.referencing_id IN (SELECT object_id FROM sys.triggers WHERE parent_id=OBJECT_ID('TURNNO.Employees'))
                UNION ALL
                SELECT 'constraint',cc.name,cc.definition FROM sys.check_constraints cc
                WHERE cc.parent_object_id=OBJECT_ID('TURNNO.Employees')
                UNION ALL
                SELECT 'index',i.name,CONCAT('unique=',i.is_unique,':',c.name)
                FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id
                JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
                WHERE i.object_id=OBJECT_ID('TURNNO.Employees')
                UNION ALL
                SELECT 'relation',fk.name,CONCAT(OBJECT_SCHEMA_NAME(fk.parent_object_id),'.',OBJECT_NAME(fk.parent_object_id),
                    ' -> ',OBJECT_SCHEMA_NAME(fk.referenced_object_id),'.',OBJECT_NAME(fk.referenced_object_id))
                FROM sys.foreign_keys fk WHERE fk.parent_object_id=OBJECT_ID('TURNNO.Employees')
                   OR fk.referenced_object_id=OBJECT_ID('TURNNO.Employees');
                """;
            foreach (var statement in System.Text.RegularExpressions.Regex.Split(metadataQuery, @"\s+UNION ALL\s+"))
            foreach (var row in await connection.QueryAsync(statement))
                Console.WriteLine(string.Join("|", ((IDictionary<string, object>)row).Values));
            return 0;
        }
        catch (Exception exception)
        {
            Console.WriteLine($"Preflight unavailable; errorType={exception.GetType().Name}; details suppressed.");
            if (exception is SqlException sql)
                foreach (SqlError error in sql.Errors)
                    Console.WriteLine($"SQL error number={error.Number}; state={error.State}; class={error.Class}.");
            return 2;
        }
    }
}
