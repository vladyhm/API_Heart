using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.SqlClient;

internal static class HinebaCatalogSearchLocalSqlTests
{
    private const string Server = @"(localdb)\MSSQLLocalDB";
    private const string CompanyId = "F0710ED6-B1D7-F111-BF5B-000D3AFBE155";

    public static async Task<int> RunAsync()
    {
        var database = $"AlphaBotSpec021Catalog_{Guid.NewGuid():N}";
        var masterString = ConnectionString("master");
        var created = false;
        try
        {
            await using (var master = new SqlConnection(masterString))
            {
                await master.OpenAsync();
                await master.ExecuteAsync($"CREATE DATABASE [{database}]");
                created = true;
            }

            await using var db = new SqlConnection(ConnectionString(database));
            await db.OpenAsync();
            await SeedObjectsAsync(db);

            Console.WriteLine("INFO fixture: instalando procedimiento SPEC 017 base.");
            await CreateCatalogSearchAsync(db, corrupted: false);
            await ApplySearchSectionAsync(db);
            var migrated = await ReadQuantityAsync(db);
            Require(migrated == 9.12500001m, "Actualizar el lector SPEC 017 perdió la cantidad decimal de cabecera.");
            var firstDefinition = await ReadDefinitionAsync(db);
            Require(firstDefinition.Contains("SPEC021-B1-GROUP-GENERAL-QUANTITY", StringComparison.Ordinal)
                && !firstDefinition.Contains("SPEC017-T012-GROUP-GENERAL-QUANTITY", StringComparison.Ordinal)
                && !firstDefinition.Contains("GeneralQuantity,GeneralQuantity", StringComparison.Ordinal),
                "El lector migrado conserva marcadores/proyecciones duplicados.");
            Console.WriteLine("PASS SPEC 021: Catalog_Search anterior de SPEC 017 se migra a decimal y sigue ejecutándose.");
            await ApplySearchSectionAsync(db);
            Require(await ReadQuantityAsync(db) == 9.12500001m,
                "Reaplicar el script al lector ya migrado dejó de ser idempotente.");
            Console.WriteLine("PASS SPEC 021: reaplicación idempotente del lector reparado.");

            Console.WriteLine("INFO fixture: instalando procedimiento SPEC 021 previamente duplicado.");
            await CreateCatalogSearchAsync(db, corrupted: true);
            var beforeRepair = false;
            try
            {
                _ = await ReadQuantityAsync(db);
            }
            catch (SqlException exception) when (exception.Number == 2705)
            {
                beforeRepair = true;
            }
            Require(beforeRepair, "El fixture del marcador 021 previo no reprodujo la columna temporal duplicada.");

            Console.WriteLine("INFO repair: reejecutando sección de Catalog_Search.");
            await ApplySearchSectionAsync(db);
            var repaired = await ReadQuantityAsync(db);
            Require(repaired == 9.12500001m, "La recuperación del lector ya instalado no restauró la cantidad decimal.");
            var repairedDefinition = await ReadDefinitionAsync(db);
            Require(repairedDefinition.Contains("SPEC021-B1-GROUP-GENERAL-QUANTITY", StringComparison.Ordinal)
                && !repairedDefinition.Contains("SPEC017-T012-GROUP-GENERAL-QUANTITY", StringComparison.Ordinal)
                && !repairedDefinition.Contains("GeneralQuantity,GeneralQuantity", StringComparison.Ordinal),
                "La recuperación dejó columnas o marcadores duplicados.");
            Console.WriteLine("PASS SPEC 021: reejecutar el script repara la instalación previa duplicada e idempotentemente deja el lector operativo.");
            return 0;
        }
        catch (Exception exception)
        {
            var sql = exception as SqlException;
            Console.Error.WriteLine($"FAIL SPEC 021 Catalog_Search LocalDB: {exception.GetType().Name} {(sql is null ? string.Empty : $"{sql.Number} línea {sql.LineNumber}")}: {exception.Message}");
            return 1;
        }
        finally
        {
            if (created)
            {
                if (!Regex.IsMatch(database, @"\AAlphaBotSpec021Catalog_[a-f0-9]{32}\z"))
                    throw new InvalidOperationException("Nombre de limpieza de base temporal inválido.");
                await using var cleanup = new SqlConnection(masterString);
                await cleanup.OpenAsync();
                await cleanup.ExecuteAsync($"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}];");
                Console.WriteLine("PASS limpieza: se eliminó únicamente la base LocalDB temporal creada por esta prueba.");
            }
        }
    }

    private static async Task SeedObjectsAsync(SqlConnection db)
    {
        await db.ExecuteAsync($"""
            IF SCHEMA_ID(N'INVENTORY') IS NULL EXEC(N'CREATE SCHEMA INVENTORY');
            CREATE TABLE INVENTORY.ProductsFamilies
            (ProductFamilyId int NOT NULL PRIMARY KEY, GeneralCompanyId uniqueidentifier NOT NULL, GeneralQuantity decimal(18,8) NULL);
            CREATE TABLE INVENTORY.Products
            (ProductId int NOT NULL PRIMARY KEY, GeneralCompanyId uniqueidentifier NOT NULL, ProductFamilyId int NOT NULL,
             PartCode nvarchar(100) NOT NULL, Description nvarchar(500) NOT NULL);
            INSERT INVENTORY.ProductsFamilies(ProductFamilyId,GeneralCompanyId,GeneralQuantity)
            VALUES (1,'{CompanyId}',9.12500001);
            INSERT INVENTORY.Products(ProductId,GeneralCompanyId,ProductFamilyId,PartCode,Description)
            VALUES (1,'{CompanyId}',1,N'SPEC21-LOCAL',N'Producto fixture');
            """);
    }

    private static async Task CreateCatalogSearchAsync(SqlConnection db, bool corrupted)
    {
        var extraBlock = corrupted ? """
              /* SPEC021-B1-GROUP-GENERAL-QUANTITY */
              ALTER TABLE #Groups ADD GeneralQuantity decimal(18,8) NULL;
              ;WITH GroupRows AS
              (
               SELECT DISTINCT g.CodeBytes,g.DescBytes,pf.ProductFamilyId,pf.GeneralQuantity
               FROM INVENTORY.Products p JOIN #Groups g
                ON CONVERT(varbinary(200),p.PartCode)=g.CodeBytes
                AND CONVERT(varbinary(1000),p.Description)=g.DescBytes
               JOIN INVENTORY.ProductsFamilies pf ON pf.ProductFamilyId=p.ProductFamilyId AND pf.GeneralCompanyId=@CompanyId
               WHERE p.GeneralCompanyId=@CompanyId
              ), GroupQuantities AS
              (
               SELECT CodeBytes,DescBytes,CASE WHEN COUNT_BIG(*) > 0 AND COUNT(GeneralQuantity) = COUNT_BIG(*)
                AND MIN(GeneralQuantity) = MAX(GeneralQuantity) THEN MIN(GeneralQuantity) ELSE NULL END AS GeneralQuantity
               FROM GroupRows GROUP BY CodeBytes,DescBytes
              )
              UPDATE g SET GeneralQuantity=q.GeneralQuantity FROM #Groups g
              JOIN GroupQuantities q ON q.CodeBytes=g.CodeBytes AND q.DescBytes=g.DescBytes;
            """ : string.Empty;
        var pageProjection = corrupted
            ? "CodeBytes,DescBytes,Codigo,Descripcion,TotalOpciones,TotalMarcas,GeneralQuantity,GeneralQuantity"
            : "CodeBytes,DescBytes,Codigo,Descripcion,TotalOpciones,TotalMarcas,GeneralQuantity";
        var resultProjection = corrupted
            ? "SELECT Codigo,Descripcion,TotalOpciones,TotalMarcas,GeneralQuantity,GeneralQuantity FROM #Page;"
            : "SELECT Codigo,Descripcion,TotalOpciones,TotalMarcas,GeneralQuantity FROM #Page;";
        await db.ExecuteAsync($"""
            CREATE OR ALTER PROCEDURE INVENTORY.Catalog_Search AS
            BEGIN
              SET NOCOUNT ON;
              DECLARE @CompanyId uniqueidentifier='{CompanyId}';
              CREATE TABLE #Filtered(ProductId int NOT NULL,Codigo nvarchar(100) NOT NULL,Descripcion nvarchar(500) NOT NULL,
                CodeBytes varbinary(200) NOT NULL,DescBytes varbinary(1000) NOT NULL,FamilyId int NOT NULL,BrandId int NOT NULL);
              INSERT #Filtered VALUES(1,N'SPEC21-LOCAL',N'Producto fixture',CONVERT(varbinary(200),N'SPEC21-LOCAL'),CONVERT(varbinary(1000),N'Producto fixture'),1,1);
              SELECT CodeBytes,DescBytes,MIN(Codigo) AS Codigo,MIN(Descripcion) AS Descripcion,
                COUNT(*) AS TotalOpciones,COUNT(DISTINCT BrandId) AS TotalMarcas
              INTO #Groups FROM #Filtered GROUP BY CodeBytes,DescBytes;
              /* SPEC017-T012-GROUP-GENERAL-QUANTITY */
              ALTER TABLE #Groups ADD GeneralQuantity int NULL;
              ;WITH GroupRows AS
              (
               SELECT DISTINCT g.CodeBytes,g.DescBytes,pf.ProductFamilyId,pf.GeneralQuantity
               FROM INVENTORY.Products p JOIN #Groups g
                ON CONVERT(varbinary(200),p.PartCode)=g.CodeBytes
                AND CONVERT(varbinary(1000),p.Description)=g.DescBytes
               JOIN INVENTORY.ProductsFamilies pf ON pf.ProductFamilyId=p.ProductFamilyId AND pf.GeneralCompanyId=@CompanyId
               WHERE p.GeneralCompanyId=@CompanyId
              ), GroupQuantities AS
              (
               SELECT CodeBytes,DescBytes,CASE WHEN COUNT_BIG(*) > 0 AND COUNT(GeneralQuantity) = COUNT_BIG(*)
                AND MIN(GeneralQuantity) = MAX(GeneralQuantity) THEN MIN(GeneralQuantity) ELSE NULL END AS GeneralQuantity
               FROM GroupRows GROUP BY CodeBytes,DescBytes
              )
              UPDATE g SET GeneralQuantity=q.GeneralQuantity FROM #Groups g
              JOIN GroupQuantities q ON q.CodeBytes=g.CodeBytes AND q.DescBytes=g.DescBytes;
              {extraBlock}
              SELECT ROW_NUMBER() OVER(ORDER BY CodeBytes,DescBytes) AS Rn,{pageProjection} INTO #Page FROM #Groups;
              {resultProjection}
            END;
            """);
    }

    private static async Task ApplySearchSectionAsync(SqlConnection db)
    {
        var root = Root();
        var scriptPath = Path.Combine(root, "specs", "021-alphabot-alphaenvia-cantidadclase", "sql", "003_catalog_readers.sql");
        var script = File.ReadAllText(scriptPath);
        var firstSection = Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)[0];
        await db.ExecuteAsync(firstSection, commandTimeout: 60);
    }

    private static async Task<decimal> ReadQuantityAsync(SqlConnection db)
    {
        var row = await db.QuerySingleAsync<SearchGroup>("EXEC INVENTORY.Catalog_Search;");
        return row.GeneralQuantity;
    }

    private static async Task<string> ReadDefinitionAsync(SqlConnection db) =>
        await db.QuerySingleAsync<string>("SELECT OBJECT_DEFINITION(OBJECT_ID(N'INVENTORY.Catalog_Search'));");

    private static string ConnectionString(string database) => new SqlConnectionStringBuilder
    {
        DataSource = Server,
        InitialCatalog = database,
        IntegratedSecurity = true,
        TrustServerCertificate = true,
        ConnectTimeout = 30
    }.ConnectionString;

    private static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) return directory.FullName;
        throw new DirectoryNotFoundException("No se encontró la raíz local del repositorio.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class SearchGroup
    {
        public string Codigo { get; set; } = string.Empty;
        public string Descripcion { get; set; } = string.Empty;
        public int TotalOpciones { get; set; }
        public int TotalMarcas { get; set; }
        public decimal GeneralQuantity { get; set; }
    }
}
