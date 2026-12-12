using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

/// <summary>
/// T005: preparación exclusivamente LocalDB. Las sondas no son la migración T006
/// ni prueban el SP de negocio. No usa configuración API, secretos o identidades reales.
/// La entrada de Program.cs y la integración del proveedor corresponden a T008.
/// </summary>
public static class Spec007CompanyRegistrationTests
{
    private const string LocalInstance = @"(localdb)\MSSQLLocalDB";
    private const string CompanyTable = "security.GeneralCompanies";
    private const string RequiredOptions = """
        SET ANSI_NULLS ON;
        SET QUOTED_IDENTIFIER ON;
        SET ANSI_PADDING ON;
        SET ANSI_WARNINGS ON;
        SET ARITHABORT ON;
        SET CONCAT_NULL_YIELDS_NULL ON;
        SET NUMERIC_ROUNDABORT OFF;
        SET NOCOUNT ON;
        """;

    public sealed record CaseResult(string Id, string Scope, string Status, string Description, string Detail);
    public sealed record PendingScenario(string Id, string Requirement, string Expected, string Dependency);
    public sealed record SetDiagnostic(string Scenario, string TargetObject, string Action, string RequestedOverrides,
        bool Accepted, int? SqlErrorNumber, string[] ReportedOptions, string? ErrorProcedure, int? ErrorLine,
        IReadOnlyDictionary<string, int?> Before, IReadOnlyDictionary<string, int?> Inside,
        IReadOnlyDictionary<string, int?> After);
    public sealed class PreparationReport
    {
        public string Spec { get; init; } = "007";
        public string Task { get; init; } = "T005";
        public string Mode { get; init; } = "PREPARACION_LOCALDB_NO_PRODUCTO";
        public string Zone { get; init; } = "America/Mexico_City";
        public string StartedAt { get; init; } = MexicoTime();
        public string? FinishedAt { get; set; }
        public string Database { get; init; } = "";
        public string Instance { get; init; } = LocalInstance;
        public bool LocalDbIdentityVerified { get; set; }
        public bool DatabaseCreated { get; set; }
        public bool DatabaseDropped { get; set; }
        public bool FinalMigrationPresent { get; set; }
        public bool FinalMigrationExecuted { get; init; } = false;
        public bool ProductApiExecuted { get; init; } = false;
        public string? SqlVersion { get; set; }
        public string State { get; set; } = "PARTIAL";
        public List<CaseResult> Cases { get; } = [];
        public List<SetDiagnostic> SetDiagnostics { get; } = [];
        public IReadOnlyList<PendingScenario> Pending { get; init; } = FinalScenarios;
        public string Limitation { get; init; } =
            "Solo esquema núcleo GeneralCompanies de metadata DEV y objetos sonda propios. " +
            "No clona los 21 consumidores ni acredita migración, estados, autorización o recorrido final.";
    }

    // Casos del proveedor preparados como contrato; no se sustituyen por una máquina de estados fake.
    public static IReadOnlyList<PendingScenario> FinalScenarios { get; } =
    [
        new("T005-FINAL-MIGRATION", "FR-015/021; AC24",
            "Aplicar el script final exacto, repetirlo y rechazar un objeto incompatible sin reescribir datos.",
            "T006: SQL final revisado y mecanismo de destino aislado; todavía no integrado."),
        new("T005-FINAL-UNIQUENESS", "FR-008/009/015; AC08/09/17",
            "Code/Name canónicos únicos, incluidos inactivos, límites UTF-16 y dos escritores concurrentes.",
            "T006 y fixture final; las sondas no sustituyen estas pruebas."),
        new("T005-FINAL-STATES", "FR-011/013/017; AC11/12/23",
            "CAPTURING/READY/CANCELLED/COMMITTED/EXPIRED e IsPending coherentes; terminales no reviven.",
            "T006 SP real, fixture sintético aislado y adaptador T008."),
        new("T005-FINAL-VIEWS", "FR-011/025; AC19/22",
            "Nonce/requestId reintentados son idempotentes; vista antigua no inicia ni confirma; historial no reactiva.",
            "T006/T008: vistas, operación y propietario sintético del ejecutor."),
        new("T005-FINAL-REVISION", "FR-012/014; AC11/14",
            "Cambio de datos invalida revisión anterior; confirmación exacta revalida autoridad sin identidades reales.",
            "T006/T008: SP y doble de identidad exclusivamente en entorno aislado."),
        new("T005-FINAL-ROLLBACK", "FR-015/016/018; AC16/18",
            "Fallo después de escribir antes de commit revierte compañía/resultado; replay postcommit no duplica.",
            "T006/T008/T023: SP real y señal inequívoca de fallo pre/postcommit."),
        new("T005-FINAL-CONSUMERS", "FR-021/025; AC21/24",
            "Conservar lectores y dependencias reales; acreditar escritores/SET fuera del esquema núcleo.",
            "Inventario/acuse T004 y representación de consumidores relevantes; las 21 FK no se simulan como reales.")
    ];

    public static async Task<int> RunAsync(string apiSourceRoot, string evidencePath)
    {
        var reportPath = Path.GetFullPath(evidencePath);
        if (File.Exists(reportPath)) throw new InvalidOperationException("La evidencia ya existe; no se sobrescribe.");
        var sourceRoot = Path.GetFullPath(apiSourceRoot);
        var runId = Guid.NewGuid();
        var databaseName = "FaroSpec007_" + runId.ToString("N");
        var report = new PreparationReport
        {
            Database = databaseName,
            FinalMigrationPresent = File.Exists(Path.Combine(sourceRoot, "DataBase", "RAG-MarVirtual", "SPEC007", "001_CompanyRegistration.sql"))
        };

        await using var master = NewConnection("master");
        try
        {
            await Check(report, "T005-PREP-GUARD", "Guardas rechazan destinos distintos antes de abrir conexión.", () =>
            {
                var invalid = new SqlConnectionStringBuilder { DataSource = "127.0.0.1,11433", InitialCatalog = "MarVirtualDb_Dev" };
                ExpectInvalidOperation(() => DemandLocalTarget(invalid, databaseName));
                ExpectInvalidOperation(() => DemandDatabaseName("MarVirtualDb_Dev"));
                return Task.CompletedTask;
            });

            await master.OpenAsync();
            Require(await ScalarInt(master, "SELECT CONVERT(INT,SERVERPROPERTY('IsLocalDB'));") == 1,
                "La instancia no acredita LocalDB; se aborta antes de crear base.");
            report.LocalDbIdentityVerified = true;
            report.SqlVersion = await ScalarString(master, "SELECT CONVERT(NVARCHAR(128),SERVERPROPERTY('ProductVersion'));");
            DemandDatabaseName(databaseName);
            Require(await ScalarInt(master, "SELECT COUNT(*) FROM sys.databases WHERE name=@name;", ("@name", databaseName)) == 0,
                "La base generada ya existe; no se adopta.");
            await Exec(master, $"CREATE DATABASE [{databaseName}] COLLATE SQL_Latin1_General_CP1_CI_AS;");
            report.DatabaseCreated = true;

            await using (var db = NewConnection(databaseName))
            {
                await db.OpenAsync();
                await DemandIdentity(db, databaseName);
                await Exec(db, "EXEC sys.sp_addextendedproperty @name=N'SPEC007_RunId',@value=@runId;",
                    ("@runId", runId.ToString("D")));
                await Exec(db, RequiredOptions);
                // Núcleo real de metadata comprobada; no se importan filas ni esquema fake de SPEC005.
                await Exec(db, """
                    EXEC(N'CREATE SCHEMA security AUTHORIZATION dbo');
                    CREATE TABLE security.GeneralCompanies(
                      Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_GeneralCompanies_Id DEFAULT NEWSEQUENTIALID(),
                      Code NVARCHAR(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
                      Name NVARCHAR(100) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
                      IsActive BIT NOT NULL CONSTRAINT DF_GeneralCompanies_IsActive DEFAULT(1),
                      CreatedAt DATETIME2(7) NOT NULL CONSTRAINT DF_GeneralCompanies_CreatedAt DEFAULT SYSUTCDATETIME(),
                      CONSTRAINT PK_GeneralCompanies PRIMARY KEY CLUSTERED(Id),
                      CONSTRAINT UQ_GeneralCompanies_Code UNIQUE NONCLUSTERED(Code));
                    """);
                await Check(report, "T005-PREP-SCHEMA", "Tipos/nulos/defaults/UQ del núcleo coinciden con metadata aprobada.",
                    () => VerifyBaseSchema(db));

                await Insert(db, "S007_PROBE_A", "SPEC007 Prueba Ámbito", active: false);
                await Check(report, "T005-PREP-BASE-CODE", "UQ original Code rechaza variante CI_AS aun con fila inactiva.",
                    () => ExpectUnique(db, "s007_probe_a", "SPEC007 Otro nombre", "UQ_GeneralCompanies_Code"));

                // Experimento de índices delimitado por nombre: NO es la migración productiva T006.
                await Exec(db, """
                    ALTER TABLE security.GeneralCompanies ADD
                      T005ProbeCodeKey AS (LTRIM(RTRIM(Code)) COLLATE SQL_Latin1_General_CP1_CI_AS) PERSISTED,
                      T005ProbeNameKey AS (LTRIM(RTRIM(Name)) COLLATE SQL_Latin1_General_CP1_CI_AS) PERSISTED;
                    CREATE UNIQUE INDEX UX_T005Probe_CodeKey ON security.GeneralCompanies(T005ProbeCodeKey);
                    CREATE UNIQUE INDEX UX_T005Probe_NameKey ON security.GeneralCompanies(T005ProbeNameKey);
                    """);
                await Check(report, "T005-PREP-INDEXABILITY", "Expresiones sonda deterministas/precisas/indexables y PERSISTED.",
                    () => VerifyProbeProperties(db));
                await Check(report, "T005-PREP-CODE-TRIM", "Índice sonda rechaza Code equivalente con U+0020 extremo.",
                    () => ExpectUnique(db, " S007_PROBE_A ", "SPEC007 Otro valor", "UX_T005Probe_CodeKey"));
                await Check(report, "T005-PREP-NAME-TRIM", "Índice sonda rechaza Name equivalente CI_AS/trim independientemente del Code.",
                    () => ExpectUnique(db, "S007_PROBE_B", " spec007 prueba ámbito ", "UX_T005Probe_NameKey"));
                await Check(report, "T005-PREP-ACCENT", "Sonda conserva distinción de acento AS, sin normalización inventada.",
                    () => Insert(db, "S007_PROBE_C", "SPEC007 Prueba Ambito", active: true));
                await Check(report, "T005-PREP-ROLLBACK", "Inserción SQL sonda realmente ejecutada se revierte antes de commit.",
                    () => VerifyRollback(db));
                await Check(report, "T005-PREP-CONNECTION-SET", "Diagnóstico de llamadores y DML correcto tras inicializar la conexión antes del RPC.",
                    () => VerifyConnectionOptions(db, report));
            }

            foreach (var scenario in FinalScenarios)
                report.Cases.Add(new(scenario.Id, "SQL_FINAL_NO_EJECUTADO", "BLOCKED", scenario.Expected,
                    report.FinalMigrationPresent
                        ? "Hay archivo T006, pero este tramo prepara sondas: falta revisar/integrar su ejecución y fixture final."
                        : "No existe 001_CompanyRegistration.sql de T006. " + scenario.Dependency));
        }
        catch (Exception ex)
        {
            report.Cases.Add(new("T005-PREP-ENVIRONMENT", "PREPARACION_AISLADA", "FAIL",
                "Preparación del entorno o esquema aislado.", SafeError(ex)));
        }
        finally
        {
            if (report.DatabaseCreated)
            {
                try
                {
                    // Se exige instancia exacta, nombre generado, propiedad de ejecución y cero adopción.
                    await using (var verify = NewConnection(databaseName))
                    {
                        await verify.OpenAsync();
                        await DemandIdentity(verify, databaseName);
                        var marker = await ScalarString(verify,
                            "SELECT CONVERT(NVARCHAR(36),value) FROM sys.extended_properties WHERE class=0 AND name=N'SPEC007_RunId';");
                        Require(marker == runId.ToString("D"), "La base no conserva el marcador propio; no se elimina.");
                    }
                    DemandDatabaseName(databaseName);
                    if (master.State != ConnectionState.Open) await master.OpenAsync();
                    Require(await ScalarInt(master, "SELECT CONVERT(INT,SERVERPROPERTY('IsLocalDB'));") == 1,
                        "Destino de limpieza no acredita LocalDB.");
                    await Exec(master, $"DROP DATABASE [{databaseName}];");
                    Require(await ScalarInt(master, "SELECT COUNT(*) FROM sys.databases WHERE name=@name;", ("@name", databaseName)) == 0,
                        "La limpieza no acreditó ausencia de la base propia.");
                    report.DatabaseDropped = true;
                    report.Cases.Add(new("T005-PREP-CLEANUP", "PREPARACION_AISLADA", "PASS",
                        "Limpieza de la base exacta creada por esta ejecución.", "Nombre, LocalDB y marcador comprobados; sin borrado por prefijo."));
                }
                catch (Exception ex)
                {
                    report.Cases.Add(new("T005-PREP-CLEANUP", "PREPARACION_AISLADA", "BLOCKED",
                        "No se fuerza limpieza si falla una guarda o queda una conexión.", SafeError(ex)));
                }
            }
            report.FinishedAt = MexicoTime();
            report.State = report.Cases.Any(c => c.Status == "FAIL") ? "FAIL" : "PARTIAL";
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
            await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        }

        foreach (var item in report.Cases) Console.WriteLine($"{item.Status} {item.Id}: {item.Description}");
        Console.WriteLine($"T005 {report.State}; probes={report.Cases.Count(c => c.Scope == "PREPARACION_AISLADA" && c.Status == "PASS")}; " +
                          $"finalBlocked={report.Cases.Count(c => c.Scope == "SQL_FINAL_NO_EJECUTADO")}; cleanup={report.DatabaseDropped}");
        return report.State == "FAIL" ? 1 : 2; // 2 = preparación PARTIAL, nunca PASS del SQL final.
    }

    private static async Task VerifyBaseSchema(SqlConnection db)
    {
        Require(await ScalarInt(db, """
            SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'security.GeneralCompanies') AND
             ((name=N'Id' AND TYPE_NAME(user_type_id)=N'uniqueidentifier' AND is_nullable=0) OR
              (name=N'Code' AND TYPE_NAME(user_type_id)=N'nvarchar' AND max_length=100 AND is_nullable=0 AND collation_name=N'SQL_Latin1_General_CP1_CI_AS') OR
              (name=N'Name' AND TYPE_NAME(user_type_id)=N'nvarchar' AND max_length=200 AND is_nullable=0 AND collation_name=N'SQL_Latin1_General_CP1_CI_AS') OR
              (name=N'IsActive' AND TYPE_NAME(user_type_id)=N'bit' AND is_nullable=0) OR
              (name=N'CreatedAt' AND TYPE_NAME(user_type_id)=N'datetime2' AND scale=7 AND is_nullable=0));
            """) == 5, "El núcleo no coincide en tipo, nulabilidad, longitud o collation.");
        Require(await ScalarInt(db, "SELECT COUNT(*) FROM sys.default_constraints WHERE parent_object_id=OBJECT_ID(N'security.GeneralCompanies');") == 3,
            "Faltan defaults reales del núcleo.");
        Require(await ScalarInt(db, "SELECT COUNT(*) FROM sys.indexes WHERE object_id=OBJECT_ID(N'security.GeneralCompanies') AND is_unique=1 AND has_filter=0 AND is_disabled=0;") == 2,
            "PK/UQ originales del núcleo no están presentes.");
    }

    private static async Task VerifyProbeProperties(SqlConnection db)
    {
        foreach (var column in new[] { "T005ProbeCodeKey", "T005ProbeNameKey" })
        {
            Require(await ScalarInt(db, """
                SELECT CONVERT(INT,COLUMNPROPERTY(OBJECT_ID(N'security.GeneralCompanies'),@column,'IsDeterministic'))
                 +CONVERT(INT,COLUMNPROPERTY(OBJECT_ID(N'security.GeneralCompanies'),@column,'IsPrecise'))
                 +CONVERT(INT,COLUMNPROPERTY(OBJECT_ID(N'security.GeneralCompanies'),@column,'IsIndexable'));
                """, ("@column", column)) == 3, "La columna sonda no acredita las tres propiedades de índice.");
            Require(await ScalarInt(db, "SELECT COUNT(*) FROM sys.computed_columns WHERE object_id=OBJECT_ID(N'security.GeneralCompanies') AND name=@column AND is_persisted=1;",
                ("@column", column)) == 1, "La columna sonda no es PERSISTED.");
        }
    }

    private static async Task VerifyRollback(SqlConnection db)
    {
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync();
        await using (var command = new SqlCommand("INSERT security.GeneralCompanies(Code,Name) VALUES(N'S007_ROLLBACK',N'SPEC007 Rollback propio');", db, transaction))
            await command.ExecuteNonQueryAsync();
        await using (var check = new SqlCommand("SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=N'S007_ROLLBACK';", db, transaction))
            Require(Convert.ToInt32(await check.ExecuteScalarAsync()) == 1, "No se acreditó la escritura antes del rollback sonda.");
        await transaction.RollbackAsync();
        Require(await ScalarInt(db, "SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=N'S007_ROLLBACK';") == 0,
            "La fila sonda sobrevivió al rollback.");
    }

    private static readonly string[] OptionNames =
    ["ANSI_NULLS", "ANSI_PADDING", "ANSI_WARNINGS", "ARITHABORT", "CONCAT_NULL_YIELDS_NULL", "QUOTED_IDENTIFIER", "NUMERIC_ROUNDABORT"];

    private static async Task VerifyConnectionOptions(SqlConnection db, PreparationReport report)
    {
        await Exec(db, RequiredOptions);
        await Exec(db, """
            CREATE PROCEDURE security.T005_ProbeInsertCompany @Code NVARCHAR(50),@Name NVARCHAR(100)
            AS
            BEGIN
              SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET ARITHABORT ON;
              SET CONCAT_NULL_YIELDS_NULL ON; SET NUMERIC_ROUNDABORT OFF; SET NOCOUNT ON;
              INSERT security.GeneralCompanies(Code,Name) VALUES(@Code,@Name);
              SELECT SESSIONPROPERTY('ANSI_NULLS'),SESSIONPROPERTY('ANSI_PADDING'),SESSIONPROPERTY('ANSI_WARNINGS'),
                     SESSIONPROPERTY('ARITHABORT'),SESSIONPROPERTY('CONCAT_NULL_YIELDS_NULL'),
                     SESSIONPROPERTY('QUOTED_IDENTIFIER'),SESSIONPROPERTY('NUMERIC_ROUNDABORT');
            END;
            """);
        Require(await ScalarInt(db, "SELECT COUNT(*) FROM sys.sql_modules WHERE object_id=OBJECT_ID(N'security.T005_ProbeInsertCompany') AND uses_ansi_nulls=1 AND uses_quoted_identifier=1;") == 1,
            "El SP sonda no capturó ANSI_NULLS/QUOTED_IDENTIFIER ON.");
        var variants = new (string Scenario, string Overrides)[]
        {
            ("CALLER_INITIALIZED", ""),
            ("ARITHABORT_OFF", "SET ARITHABORT OFF;"),
            ("QUOTED_IDENTIFIER_OFF", "SET QUOTED_IDENTIFIER OFF;"),
            ("NUMERIC_ROUNDABORT_ON", "SET NUMERIC_ROUNDABORT ON;"),
            ("ANSI_WARNINGS_OFF", "SET ANSI_WARNINGS OFF;"),
            ("COMBINED_INCOMPATIBLE", "SET QUOTED_IDENTIFIER OFF; SET ANSI_WARNINGS OFF; SET ARITHABORT OFF; SET CONCAT_NULL_YIELDS_NULL OFF; SET NUMERIC_ROUNDABORT ON;")
        };
        for (var index = 0; index < variants.Length; index++)
        {
            var variant = variants[index];
            await Exec(db, RequiredOptions);
            if (variant.Overrides.Length != 0) await Exec(db, variant.Overrides);
            var before = await ReadOptions(db);
            var inside = new Dictionary<string, int?>();
            var code = $"S007_SET_PROBE_{index}";
            SqlException? sqlError = null;
            try
            {
                await using var command = new SqlCommand("security.T005_ProbeInsertCompany", db) { CommandType = CommandType.StoredProcedure };
                command.Parameters.Add("@Code", SqlDbType.NVarChar, 50).Value = code;
                command.Parameters.Add("@Name", SqlDbType.NVarChar, 100).Value = $"SPEC007 Opciones sonda {index}";
                await using var reader = await command.ExecuteReaderAsync();
                Require(await reader.ReadAsync(), "El SP sonda no devolvió sus opciones observadas.");
                for (var option = 0; option < OptionNames.Length; option++)
                    inside[OptionNames[option]] = reader.IsDBNull(option) ? null : Convert.ToInt32(reader.GetValue(option));
            }
            catch (SqlException ex) { sqlError = ex; }
            var after = await ReadOptions(db);
            report.SetDiagnostics.Add(new(variant.Scenario, CompanyTable, "RPC security.T005_ProbeInsertCompany -> INSERT",
                variant.Overrides.Length == 0 ? "RequiredOptions antes del RPC" : variant.Overrides,
                sqlError is null, sqlError?.Number,
                sqlError is null ? [] : OptionNames.Where(name => sqlError.Message.Contains(name, StringComparison.OrdinalIgnoreCase)).ToArray(),
                sqlError?.Procedure, sqlError?.LineNumber, before, inside, after));
            await Exec(db, RequiredOptions);
            var rows = await ScalarInt(db, "SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=@code;", ("@code", code));
            Require(rows == (sqlError is null ? 1 : 0), "El resultado del RPC no coincide con la persistencia sintética observada.");
            if (sqlError is not null) Require(sqlError.Number == 1934, "El diagnóstico produjo un error distinto de la incompatibilidad SET esperada.");
            if (index == 0)
            {
                Require(sqlError is null, "El RPC inicializado con opciones requeridas no pudo escribir.");
                Require(inside["ANSI_WARNINGS"] == 1 && inside["ARITHABORT"] == 1 &&
                        inside["CONCAT_NULL_YIELDS_NULL"] == 1 && inside["NUMERIC_ROUNDABORT"] == 0,
                    "La ruta inicializada no acreditó las opciones runtime requeridas.");
            }
        }

        // Ruta directa ajena al SP: registrar rechazo real y demostrar corrección local antes del RPC/DML.
        await Exec(db, RequiredOptions);
        await Exec(db, "SET QUOTED_IDENTIFIER OFF; SET NUMERIC_ROUNDABORT ON;");
        var directBefore = await ReadOptions(db);
        SqlException? directError = null;
        try
        {
            try
            {
                await Insert(db, "S007_DIRECT_BAD_SET", "SPEC007 Directo incompatible", active: true);
                throw new InvalidOperationException("DML directo con QUOTED_IDENTIFIER OFF fue aceptado inesperadamente.");
            }
            catch (SqlException ex) when (ex.Number == 1934) { directError = ex; }
            report.SetDiagnostics.Add(new("DIRECT_INCOMPATIBLE", CompanyTable, "INSERT directo", "SET QUOTED_IDENTIFIER OFF; SET NUMERIC_ROUNDABORT ON;",
                false, directError?.Number,
                directError is null ? [] : OptionNames.Where(name => directError.Message.Contains(name, StringComparison.OrdinalIgnoreCase)).ToArray(),
                directError?.Procedure, directError?.LineNumber, directBefore, new Dictionary<string, int?>(), await ReadOptions(db)));
        }
        finally { await Exec(db, RequiredOptions); }
        Require(await ScalarInt(db, "SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=N'S007_DIRECT_BAD_SET';") == 0,
            "El DML directo incompatible dejó fila.");
        await Insert(db, "S007_DIRECT_BAD_SET", "SPEC007 Directo incompatible", active: true);
        Require(await ScalarInt(db, "SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=N'S007_DIRECT_BAD_SET';") == 1,
            "La inicialización de conexión no corrigió la escritura sonda directa.");
    }

    private static async Task<Dictionary<string, int?>> ReadOptions(SqlConnection db)
    {
        await using var command = new SqlCommand("SELECT " + string.Join(",", OptionNames.Select(name => $"SESSIONPROPERTY('{name}')")) + ";", db);
        await using var reader = await command.ExecuteReaderAsync();
        Require(await reader.ReadAsync(), "No se pudieron observar opciones de la conexión sonda.");
        var values = new Dictionary<string, int?>();
        for (var index = 0; index < OptionNames.Length; index++)
            values[OptionNames[index]] = reader.IsDBNull(index) ? null : Convert.ToInt32(reader.GetValue(index));
        return values;
    }

    private static async Task ExpectUnique(SqlConnection db, string code, string name, string expectedConstraint)
    {
        try { await Insert(db, code, name, active: true); }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            Require(ex.Message.Contains(expectedConstraint, StringComparison.Ordinal), "El conflicto no acredita el índice/restricción esperado.");
            return;
        }
        throw new InvalidOperationException("El conflicto sintético esperado fue aceptado.");
    }

    private static Task Insert(SqlConnection db, string code, string name, bool active) =>
        Exec(db, "INSERT security.GeneralCompanies(Code,Name,IsActive) VALUES(@code,@name,@active);",
            ("@code", code), ("@name", name), ("@active", active));

    private static SqlConnection NewConnection(string database)
    {
        if (database != "master") DemandDatabaseName(database);
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = LocalInstance, InitialCatalog = database, IntegratedSecurity = true,
            TrustServerCertificate = true, ConnectTimeout = 8, Pooling = false
        };
        DemandLocalTarget(builder, database);
        return new SqlConnection(builder.ConnectionString);
    }

    private static void DemandLocalTarget(SqlConnectionStringBuilder builder, string expectedDatabase)
    {
        Require(builder.DataSource == LocalInstance && builder.InitialCatalog == expectedDatabase && builder.IntegratedSecurity && !builder.Pooling,
            "Solo se permite la instancia LocalDB fija y la base propia exacta.");
        if (expectedDatabase != "master") DemandDatabaseName(expectedDatabase);
    }

    private static void DemandDatabaseName(string database) =>
        Require(Regex.IsMatch(database, "^FaroSpec007_[0-9a-f]{32}$", RegexOptions.CultureInvariant), "Nombre de base fuera del manifiesto aislado007.");

    private static async Task DemandIdentity(SqlConnection db, string expectedDatabase)
    {
        DemandDatabaseName(expectedDatabase);
        Require(await ScalarInt(db, "SELECT CASE WHEN DB_NAME()=@name AND CONVERT(INT,SERVERPROPERTY('IsLocalDB'))=1 THEN 1 ELSE 0 END;",
            ("@name", expectedDatabase)) == 1, "La conexión no acredita base propia LocalDB.");
    }

    private static async Task Check(PreparationReport report, string id, string description, Func<Task> action)
    {
        try { await action(); report.Cases.Add(new(id, "PREPARACION_AISLADA", "PASS", description, "Sonda técnica real; no resultado de SQL final ni QA.")); }
        catch (Exception ex) { report.Cases.Add(new(id, "PREPARACION_AISLADA", "FAIL", description, SafeError(ex))); }
    }

    private static SqlCommand Command(SqlConnection db, string sql, (string Name, object Value)[] parameters)
    {
        var command = new SqlCommand(sql, db) { CommandTimeout = 15 };
        foreach (var parameter in parameters) command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        return command;
    }
    private static async Task Exec(SqlConnection db, string sql, params (string Name, object Value)[] parameters)
    { await using var command = Command(db, sql, parameters); await command.ExecuteNonQueryAsync(); }
    private static async Task<int> ScalarInt(SqlConnection db, string sql, params (string Name, object Value)[] parameters)
    { await using var command = Command(db, sql, parameters); return Convert.ToInt32(await command.ExecuteScalarAsync()); }
    private static async Task<string?> ScalarString(SqlConnection db, string sql, params (string Name, object Value)[] parameters)
    { await using var command = Command(db, sql, parameters); return Convert.ToString(await command.ExecuteScalarAsync()); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static void ExpectInvalidOperation(Action action)
    { try { action(); } catch (InvalidOperationException) { return; } throw new InvalidOperationException("La guarda aceptó un destino no autorizado."); }
    private static string SafeError(Exception error) => error is SqlException sql
        ? $"Error SQL {sql.Number}; texto/valores omitidos."
        : error is InvalidOperationException ? error.Message : $"{error.GetType().Name}; detalle privado omitido.";
    private static string MexicoTime() => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
        TimeZoneInfo.FindSystemTimeZoneById("Central Standard Time (Mexico)")).ToString("O");
}
