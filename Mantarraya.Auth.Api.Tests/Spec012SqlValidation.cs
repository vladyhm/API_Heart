using System.Text.Json;
using Microsoft.Data.SqlClient;

// Herramienta explícita, fuera de la suite con dobles. No registra cadena, usuario, password ni filas personales.
internal static class Spec012SqlValidation
{
    internal static readonly string[] Scripts=["015_SPEC012_DeviceAuthorizationSchema.sql","015_SPEC012_RequestProtection.sql","015_SPEC012_GetAuthorizationState.sql","015_SPEC012_PreRegister.sql"];
    internal static SqlConnection Connection(string configurationPath)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(configurationPath));
        var raw = doc.RootElement.GetProperty("ConnectionStrings").GetProperty("DefaultConnection").GetString();
        var builder = new SqlConnectionStringBuilder(raw);
        if (builder.DataSource != "tcp:sql-mantarraya.database.windows.net,1433" || builder.InitialCatalog != "MarVirtualDb")
            throw new InvalidOperationException("TARGET_NOT_APPROVED");
        builder.ConnectTimeout = 15;
        return new SqlConnection(builder.ConnectionString);
    }

    internal static async Task<int> CreateAdministrationObjectsAsync(string configurationPath)
    {
        try
        {
            await using var c=Connection(configurationPath);await c.OpenAsync();await using var tx=(SqlTransaction)await c.BeginTransactionAsync();
            await using(var guard=c.CreateCommand())
            {
                guard.Transaction=tx;guard.CommandText="""
                    IF EXISTS(SELECT 1 FROM sys.objects WHERE schema_id=SCHEMA_ID(N'TURNNO') AND name IN
                     (N'KioskDevicePreRegistration_GetPending',N'KioskDevicePreRegistration_Authorize',N'KioskDeviceNotification_Claim',N'KioskDeviceNotification_RecordRecipients',N'KioskDeviceNotification_CompleteDelivery'))
                     OR EXISTS(SELECT 1 FROM sys.objects WHERE schema_id=SCHEMA_ID(N'security') AND name IN(N'KioskAdministration_CheckAccess',N'KioskAdministration_GetNotificationRecipients'))
                     OR TYPE_ID(N'TURNNO.KioskDeviceNotificationRecipients') IS NOT NULL
                    THROW 50140,'EXISTING_OBJECT_REQUIRES_CONFIRMATION',1;
                    """;await guard.ExecuteNonQueryAsync();
            }
            foreach(var path in new[]{"TURNNO/015_SPEC012_Administration.sql","TURNNO/015_SPEC012_Notifications.sql","security/015_SPEC012_KioskAdministration.sql","security/015_SPEC012_NotificationRecipients.sql"})
                foreach(var batch in System.Text.RegularExpressions.Regex.Split(File.ReadAllText("API/DataBase/"+path),@"(?im)^GO\s*(?:--[^\r\n]*)?$"))
                {
                    if(string.IsNullOrWhiteSpace(batch))continue;
                    await using var command=c.CreateCommand();command.Transaction=tx;command.CommandTimeout=30;
                    command.CommandText=System.Text.RegularExpressions.Regex.Replace(batch,@"(?im)^CREATE OR ALTER PROCEDURE","CREATE PROCEDURE");await command.ExecuteNonQueryAsync();
                }
            await tx.CommitAsync();Console.WriteLine("SPEC012_ADMINISTRATION_OBJECTS_CREATED procedures=7 type=1 existing-objects-not-replaced roles-not-created");return 0;
        }
        catch(SqlException ex){Console.WriteLine($"SPEC012_ADMINISTRATION_OBJECTS_FAILED SQL_NUMBER={ex.Number} LINE={ex.LineNumber}");return 2;}
        catch(Exception ex){Console.WriteLine($"SPEC012_ADMINISTRATION_OBJECTS_FAILED TYPE={ex.GetType().Name}");return 2;}
    }

    internal static async Task<int> CreateNewObjectsAsync(string configurationPath)
    {
        try
        {
            await using var connection=Connection(configurationPath);await connection.OpenAsync();
            await using var transaction=(SqlTransaction)await connection.BeginTransactionAsync();
            await using(var guard=connection.CreateCommand())
            {
                guard.Transaction=transaction;
                guard.CommandText="""
                    IF EXISTS(SELECT 1 FROM sys.objects WHERE schema_id=SCHEMA_ID(N'TURNNO') AND name IN
                      (N'KioskDevicePreRegistration',N'KioskDeviceRequestNonce',N'KioskDeviceRequestRateWindow',
                       N'KioskDeviceNotificationOutbox',N'KioskDeviceNotificationDelivery',N'KioskDeviceRequest_Protect',
                       N'KioskDevice_GetAuthorizationState',N'KioskDevice_PreRegister'))
                      THROW 50140,'EXISTING_OBJECT_REQUIRES_CONFIRMATION',1;
                    """;
                await guard.ExecuteNonQueryAsync();
            }
            foreach(var script in Scripts)
            {
                var text=File.ReadAllText(Path.Combine("API","DataBase","TURNNO",script));
                foreach(var batch in System.Text.RegularExpressions.Regex.Split(text,@"(?im)^GO\s*(?:--[^\r\n]*)?$"))
                {
                    if(string.IsNullOrWhiteSpace(batch))continue;
                    await using var command=connection.CreateCommand();command.Transaction=transaction;command.CommandTimeout=30;
                    command.CommandText=System.Text.RegularExpressions.Regex.Replace(batch,@"(?im)^CREATE OR ALTER PROCEDURE", "CREATE PROCEDURE");
                    await command.ExecuteNonQueryAsync();
                }
            }
            await transaction.CommitAsync();
            Console.WriteLine("SPEC012_NEW_OBJECTS_CREATED no-existing-objects-replaced");return 0;
        }
        catch(SqlException ex){Console.WriteLine($"SPEC012_NEW_OBJECTS_FAILED SQL_NUMBER={ex.Number} LINE={ex.LineNumber}");return 2;}
        catch(Exception ex){Console.WriteLine($"SPEC012_NEW_OBJECTS_FAILED TYPE={ex.GetType().Name}");return 2;}
    }

    internal static async Task<int> PreflightAsync(string configurationPath)
    {
        try
        {
            await using var connection = Connection(configurationPath);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandTimeout = 20;
            command.CommandText = """
                SELECT DB_NAME() AS DatabaseName,
                  OBJECT_ID(N'TURNNO.KioskDevice',N'U') AS KioskDeviceObject,
                  HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE TABLE') AS CanCreateTable,
                  HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE PROCEDURE') AS CanCreateProcedure,
                  HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE SCHEMA') AS CanCreateSchema;
                SELECT SCHEMA_NAME(schema_id) AS SchemaName,name,type_desc FROM sys.objects
                  WHERE name LIKE 'KioskDevice%';
                SELECT name,CONVERT(nvarchar(200),value) AS EnvironmentValue FROM sys.extended_properties
                  WHERE class=0 AND name IN (N'Environment',N'EnvironmentName');
                """;
            await using var reader = await command.ExecuteReaderAsync();
            var resultSet = 0;
            do
            {
                while (await reader.ReadAsync())
                {
                    var fields = Enumerable.Range(0,reader.FieldCount).ToDictionary(reader.GetName,
                        i => reader.IsDBNull(i) ? null : reader.GetValue(i));
                    Console.WriteLine(JsonSerializer.Serialize(new { resultSet, metadata=fields }));
                }
                resultSet++;
            } while (await reader.NextResultAsync());
            Console.WriteLine("SPEC012_SQL_PREFLIGHT_READ_ONLY_COMPLETED");
            return 0;
        }
        catch (SqlException ex) { Console.WriteLine($"SPEC012_SQL_PREFLIGHT_FAILED SQL_NUMBER={ex.Number}"); return 2; }
        catch (Exception ex) { Console.WriteLine($"SPEC012_SQL_PREFLIGHT_FAILED TYPE={ex.GetType().Name}"); return 2; }
    }
}
