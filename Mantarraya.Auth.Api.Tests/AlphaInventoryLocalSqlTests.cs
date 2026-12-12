using System.Data;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Hineba.AlphaInventory;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Inventory;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

internal static class AlphaInventoryLocalSqlTests
{
    private const string Prefix = "AlphaBotSpec018_";
    private const string Server = @"(localdb)\MSSQLLocalDB";
    private const string Migration005 = "20261112_alphabot_alpha_inventory_005_variable_quantity_validation.sql";

    public static async Task<int> RunAsync(string path)
    {
        var dbName = Prefix + Guid.NewGuid().ToString("N");
        var masterString = ConnectionString("master");
        var created = false;
        try
        {
            var originals = AlphaInventoryTestData.ReadFullTxt(path);
            var originalHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            await using var master = new SqlConnection(masterString);
            await master.OpenAsync();
            await master.ExecuteAsync($"CREATE DATABASE [{dbName}]");
            created = true;
            await using var db = new SqlConnection(ConnectionString(dbName));
            await db.OpenAsync();
            foreach (var name in new[] { "20261112_alphabot_alpha_inventory_001_schema.sql",
                         "20261112_alphabot_alpha_inventory_002_procedures.sql",
                         "20261112_alphabot_alpha_inventory_003_current_projection.sql" })
                await ExecuteScript(db, name, apply: true);
            Console.WriteLine("PASS SQL: instalación 001/002/003 en base temporal exclusiva.");

            var oldId = await db.QuerySingleAsync<long>("""
                INSERT HINEBA.ALPHA_INVENTARIO_IMPORTACION
                (NombreArchivo, HashSHA256, UrlAcceso, UrlModulo, PeriodoAlpha, Estado, TotalLineasDetectadas, TotalRecibidas)
                OUTPUT inserted.IdImportacion
                VALUES (N'fixture-anterior.txt', REPLICATE('A',64), N'https://local.invalid/', N'https://local.invalid/', N'fixture', N'Completada', @Count, @Count);
                """, new { Count = originals.Length });
            var legacy = originals.Select((line, index) => new AlphaInventoryLineRequest
            {
                NumeroLinea = index + 1, Almacen = line[..10].Trim(), ProductoAlphaId = line.Substring(10, 61).Trim(),
                ExistenciaFisica = Math.Max(0m, decimal.Parse(line.Substring(71, 7).Trim(), CultureInfo.InvariantCulture)),
                LineaOriginal = line
            }).ToList();
            var seed = Table(legacy);
            seed.Columns.Add("IdImportacion", typeof(long));
            foreach (DataRow row in seed.Rows) row["IdImportacion"] = oldId;
            using (var bulk = new SqlBulkCopy(db))
            {
                bulk.DestinationTableName = "HINEBA.ALPHA_INVENTARIO_STAGING";
                foreach (DataColumn column in seed.Columns) bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
                await bulk.WriteToServerAsync(seed);
            }
            var before = await Snapshot(db);
            await ExecuteScript(db, Migration005, apply: false);
            Require(before == await Snapshot(db), "La previsualización cambió datos.");
            Require(await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM sys.objects WHERE name = 'FN_PARSE_ALPHA_INVENTARIO'") == 0,
                "La previsualización dejó DDL aplicado.");
            Console.WriteLine("PASS SQL: previsualización sin cambios de datos ni función instalada.");

            await ExecuteScript(db, Migration005, apply: true);
            await AssertStored(db, originals);
            var repaired = await Snapshot(db);
            await ExecuteScript(db, Migration005, apply: true);
            Require(repaired == await Snapshot(db), "Reejecución 005 cambió metadatos o datos.");
            Console.WriteLine($"PASS SQL: reparación de {originals.Length} filas desde fuente e idempotencia exacta.");

            await db.ExecuteAsync("UPDATE HINEBA.ALPHA_INVENTARIO_STAGING SET LineaOriginal = STUFF(LineaOriginal,78,1,N'X') WHERE NumeroLinea=1");
            var damaged = await Snapshot(db);
            await ExpectSqlError(() => ExecuteScript(db, Migration005, apply: true), 51853);
            Require(damaged == await Snapshot(db), "Migración fallida alteró datos.");
            await db.ExecuteAsync("UPDATE HINEBA.ALPHA_INVENTARIO_STAGING SET LineaOriginal=@Line WHERE NumeroLinea=1", new { Line = originals[0] });
            Require(repaired == await Snapshot(db), "La recuperación del fixture cambió otros campos.");

            await db.ExecuteAsync("""
                INSERT HINEBA.ALPHA_INVENTARIO_STAGING
                (IdImportacion,NumeroLinea,Almacen,ProductoAlphaId,ExistenciaFisica,LineaOriginal,FechaUltimoCambio)
                VALUES (@Id,1,N'GENERAL',N'ALIAS-CORRUPTO-LOCAL',0,@Line,DATEADD(second,1,SYSUTCDATETIME()));
                """, new { Id = oldId, Line = originals[0] });
            await ExecuteScript(db, Migration005, apply: true);
            await AssertStored(db, originals);
            Console.WriteLine("PASS SQL: fuente inválida revierte; convergencia conserva la fila más reciente.");

            await ExecuteScript(db, "20261113_alphabot_alpha_inventory_006_bi_schema.sql", apply: true);
            Console.WriteLine("PASS SQL: migración 006 aplicada en LocalDB temporal.");
            await ExecuteScript(db, "20261113_alphabot_alpha_inventory_007_bi_procedures.sql", apply: true);
            Console.WriteLine("PASS SQL: migración 007 aplicada en LocalDB temporal.");
            await db.ExecuteAsync("""
                IF SCHEMA_ID(N'INVENTORY') IS NULL EXEC(N'CREATE SCHEMA INVENTORY');
                CREATE TABLE INVENTORY.ProductsFamilies(ProductFamilyId int NOT NULL PRIMARY KEY,GeneralCompanyId uniqueidentifier NOT NULL,GeneralQuantity int NULL);
                CREATE TABLE INVENTORY.Products(ProductId int NOT NULL PRIMARY KEY,GeneralCompanyId uniqueidentifier NOT NULL,ProductFamilyId int NOT NULL,PartCode nvarchar(100) NOT NULL);
                INSERT INVENTORY.ProductsFamilies(ProductFamilyId,GeneralCompanyId,GeneralQuantity)
                VALUES (1,'F0710ED6-B1D7-F111-BF5B-000D3AFBE155',77),(2,'F0710ED6-B1D7-F111-BF5B-000D3AFBE155',NULL);
                """);
            await db.ExecuteAsync("ALTER TABLE HINEBA.ALPHA_INVENTARIO_BI_STAGING ADD Clase varchar(100) NULL;");
            await db.ExecuteAsync("""
                DECLARE @LegacyImportRows table(IdImportacion bigint);
                INSERT HINEBA.ALPHA_INVENTARIO_IMPORTACION
                    (NombreArchivo,HashSHA256,UrlAcceso,UrlModulo,PeriodoAlpha,Estado,TotalLineasDetectadas,TotalRecibidas)
                OUTPUT inserted.IdImportacion INTO @LegacyImportRows
                VALUES (N'legacy-class-fixture.html',REPLICATE('F',64),N'https://local.invalid/',N'https://local.invalid/',N'fixture',N'Completada',1,1);
                INSERT HINEBA.ALPHA_INVENTARIO_BI_STAGING
                    (IdImportacion,NumeroLinea,Almacen,Codigo,Descripcion,Clase,Cantidad,CostoRegularUnitario)
                SELECT IdImportacion,1,N'HINEBA',N'LEGACY-CLASS',N'Clase preexistente', 'ACCE',1,1 FROM @LegacyImportRows;
                """);
            await ExecuteSpec021Script(db, "001_schema.sql");
            Require(await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'HINEBA.ALPHA_INVENTARIO_BI_STAGING') AND name=N'Clase' AND system_type_id=231 AND max_length=200 AND is_nullable=1") == 1,
                "SPEC 021 no normalizó Clase varchar a nvarchar(100) nullable.");
            Require(await db.QuerySingleAsync<string>("SELECT Clase FROM HINEBA.ALPHA_INVENTARIO_BI_STAGING WHERE Codigo=N'LEGACY-CLASS'") == "ACCE",
                "La migración de Clase no preservó el valor varchar preexistente.");
            await db.ExecuteAsync("DELETE FROM HINEBA.ALPHA_INVENTARIO_BI_STAGING WHERE Codigo=N'LEGACY-CLASS'; DELETE FROM HINEBA.ALPHA_INVENTARIO_IMPORTACION WHERE NombreArchivo=N'legacy-class-fixture.html';");
            await ExecuteSpec021Script(db, "002_bi_procedures.sql");
            var spec021BeforeReplay = await db.QuerySingleAsync<string>("""
                SELECT CONCAT((SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'HINEBA.ALPHA_INVENTARIO_BI_STAGING') AND name=N'Clase' AND system_type_id=231 AND max_length=200 AND is_nullable=1),N'|',
                    (SELECT precision FROM sys.columns WHERE object_id=OBJECT_ID(N'INVENTORY.ProductsFamilies') AND name=N'GeneralQuantity'),N'|',
                    (SELECT scale FROM sys.columns WHERE object_id=OBJECT_ID(N'INVENTORY.ProductsFamilies') AND name=N'GeneralQuantity'));
                """);
            await ExecuteSpec021Script(db, "001_schema.sql");
            await ExecuteSpec021Script(db, "002_bi_procedures.sql");
            Require(spec021BeforeReplay == await db.QuerySingleAsync<string>("""
                SELECT CONCAT((SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'HINEBA.ALPHA_INVENTARIO_BI_STAGING') AND name=N'Clase' AND system_type_id=231 AND max_length=200 AND is_nullable=1),N'|',
                    (SELECT precision FROM sys.columns WHERE object_id=OBJECT_ID(N'INVENTORY.ProductsFamilies') AND name=N'GeneralQuantity'),N'|',
                    (SELECT scale FROM sys.columns WHERE object_id=OBJECT_ID(N'INVENTORY.ProductsFamilies') AND name=N'GeneralQuantity'));
                """), "Reaplicar las migraciones SPEC 021 alteró el esquema ya instalado.");
            Require(await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'HINEBA.ALPHA_INVENTARIO_BI_STAGING') AND name=N'Clase'") == 1,
                "SPEC 021 no agregó Clase al staging BI.");
            Require(await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'INVENTORY.ProductsFamilies') AND name=N'GeneralQuantity' AND precision=18 AND scale=8") == 1,
                "SPEC 021 no convirtió GeneralQuantity a decimal(18,8).");
            Console.WriteLine("PASS SPEC 021: migración local actualiza tipos, añade Clase y compila SP de recepción/finalización.");
            Require(await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'HINEBA.ALPHA_INVENTARIO_IMPORTACION') AND name=N'TipoCarga'") == 1,
                "006 no creó TipoCarga.");
            Require(await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM sys.objects WHERE object_id=OBJECT_ID(N'HINEBA.ALPHA_INVENTARIO_BI_STAGING') AND type=N'U'") == 1,
                "006 no creó el staging BI.");
            Require(await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'HINEBA.ALPHA_INVENTARIO_BI_STAGING') AND name IN (N'Cantidad',N'CostoRegularUnitario') AND precision=18 AND scale=8") == 2,
                "El staging BI debe conservar decimal(18,8).");
            Console.WriteLine("PASS SQL: migraciones 006/007 instaladas en LocalDB temporal; esquema BI y SP compartidos presentes.");

            var fullRequest = Request(originals, originalHash);
            await AssertSqlParser(db, fullRequest.Lineas);
            var corpus = AlphaInventoryTestData.ValidCases().Select((fixture, index) => new AlphaInventoryLineRequest
            {
                NumeroLinea = index + 1, Almacen = fixture.Warehouse, ProductoAlphaId = fixture.Product,
                ExistenciaFisica = Math.Max(0m, fixture.Source), LineaOriginal = fixture.Line
            }).ToList();
            await AssertSqlParser(db, corpus);
            foreach (var line in AlphaInventoryTestData.InvalidCases())
                Require(await db.QuerySingleAsync<bool>("SELECT EsValida FROM HINEBA.FN_PARSE_ALPHA_INVENTARIO(@Line)", new { Line = line }) == false,
                    "SQL aceptó una línea inválida.");
            Console.WriteLine($"PASS SQL: función independiente coincide con {originals.Length} filas reales, 2692 fixtures válidos y rechaza 18 inválidos.");

            await db.ExecuteAsync("DELETE FROM HINEBA.ALPHA_INVENTARIO_STAGING; DELETE FROM HINEBA.ALPHA_INVENTARIO_IMPORTACION;");
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["Sql:ConnectionString"] = ConnectionString(dbName) }).Build();
            var repository = new RagAlphaInventoryRepository(config);
            using var host = new AlphaInventoryHttpHarness(repository);
            var loaded = await Post(host.Client, fullRequest);
            Require(loaded.TotalRecibidas == originals.Length && !loaded.EsDuplicada, "Carga HTTP completa no fue confirmada.");
            await AssertStored(db, originals);
            var loadedSnapshot = await Snapshot(db);
            var duplicate = await Post(host.Client, fullRequest);
            Require(duplicate.EsDuplicada && duplicate.IdImportacion == loaded.IdImportacion && loadedSnapshot == await Snapshot(db),
                "Hash duplicado mutó staging.");
            var statusResponse = await host.Client.PostAsJsonAsync("/api/rag/inventory/alpha/status", new AlphaInventoryStatusRequest(loaded.IdImportacion));
            Require(statusResponse.StatusCode == HttpStatusCode.OK, "Status HTTP no responde.");
            var status = await statusResponse.Content.ReadFromJsonAsync<AlphaInventoryStatusResponse>();
            Require(status?.TotalRecibidas == originals.Length, "Status no refleja todas las líneas.");
            Console.WriteLine($"PASS HTTP→API→repo→SP→SQL: {originals.Length}/{originals.Length} valores exactos; status y hash duplicado sin cambios.");

            var differentBytesHash = Convert.ToHexString(SHA256.HashData(Encoding.GetEncoding(1252).GetBytes(string.Join('\n', originals))));
            var same = await Post(host.Client, Request(originals, differentBytesHash));
            Require(!same.EsDuplicada && loadedSnapshot == await Snapshot(db), "Cantidad igual cambió IdImportacion/metadatos.");
            var changed = originals.ToArray();
            var first = AlphaInventoryTestData.Oracle(changed[0]);
            changed[0] = AlphaInventoryTestData.Row(first.Warehouse, first.Product, "9999999.9999");
            var changedResponse = await Post(host.Client, Request(changed));
            await AssertStored(db, changed);
            Require(await db.QuerySingleAsync<long>("SELECT IdImportacion FROM HINEBA.ALPHA_INVENTARIO_STAGING WHERE Almacen=@Warehouse AND ProductoAlphaId=@Product",
                new { first.Warehouse, first.Product }) == changedResponse.IdImportacion, "Cambio no actualizó IdImportacion.");
            var absentBefore = await Snapshot(db);
            await Post(host.Client, Request([changed[0]]));
            Require(absentBefore == await Snapshot(db), "Clave ausente o cantidad igual sufrió cambios.");
            Console.WriteLine("PASS MERGE: cantidad igual conserva metadatos; cantidad distinta actualiza IdImportacion; ausentes permanecen.");

            var rollbackLines = Enumerable.Range(1, 101).Select(i => AlphaInventoryTestData.Row("HINEBA", $"ROLL-{i:D6}", "8.0000")).ToArray();
            var malformed = Request(rollbackLines);
            var last = malformed.Lineas[^1];
            malformed.Lineas[^1] = new AlphaInventoryLineRequest { NumeroLinea = 101, Almacen = last.Almacen,
                ProductoAlphaId = last.ProductoAlphaId, ExistenciaFisica = 18m, LineaOriginal = last.LineaOriginal };
            var beforeRollback = await Snapshot(db);
            var headerCount = await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM HINEBA.ALPHA_INVENTARIO_IMPORTACION");
            using (var rejection = await host.Client.PostAsJsonAsync("/api/rag/inventory/alpha/import", malformed))
                Require(rejection.StatusCode == HttpStatusCode.BadRequest, "API no rechazó la última fila inválida.");
            Require(headerCount == await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM HINEBA.ALPHA_INVENTARIO_IMPORTACION"), "Rechazo API creó cabecera.");
            await ExpectSqlError(() => repository.ImportAsync(malformed, CancellationToken.None), 51815);
            Require(beforeRollback == await Snapshot(db) && headerCount == await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM HINEBA.ALPHA_INVENTARIO_IMPORTACION"),
                "Fallo de segundo lote no revirtió cabecera y primer lote.");
            Console.WriteLine("PASS rollback: API rechaza última fila antes de escritura; SQL independiente revierte cabecera y primer lote de 100.");

            await db.ExecuteAsync("""
                CREATE TRIGGER HINEBA.TR_SPEC018_READBACK ON HINEBA.ALPHA_INVENTARIO_STAGING AFTER INSERT, UPDATE AS
                BEGIN
                    SET NOCOUNT ON;
                    UPDATE s SET ExistenciaFisica=7
                    FROM HINEBA.ALPHA_INVENTARIO_STAGING s INNER JOIN inserted i ON i.IdStaging=s.IdStaging
                    WHERE i.ProductoAlphaId=N'CORRUPT-READBACK' AND s.ExistenciaFisica<>7;
                END;
                """);
            rollbackLines[^1] = AlphaInventoryTestData.Row("HINEBA", "CORRUPT-READBACK", "8.0000");
            using (var rejection = await host.Client.PostAsJsonAsync("/api/rag/inventory/alpha/import", Request(rollbackLines)))
            {
                Require(rejection.StatusCode == HttpStatusCode.ServiceUnavailable, "Readback no bloqueó la carga HTTP.");
                Require(!(await rejection.Content.ReadAsStringAsync()).Contains("51857"), "SQL detalle expuesto al cliente.");
            }
            await ExpectSqlError(() => repository.ImportAsync(Request(rollbackLines), CancellationToken.None), 51857);
            Require(beforeRollback == await Snapshot(db) && headerCount == await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM HINEBA.ALPHA_INVENTARIO_IMPORTACION"),
                "Readback fallido no revirtió toda la importación.");
            await db.ExecuteAsync("DROP TRIGGER HINEBA.TR_SPEC018_READBACK");
            Console.WriteLine("PASS readback: alteración inducida por trigger detectada; rollback completo de ambos lotes y cabecera.");
            await Post(host.Client, Request([AlphaInventoryTestData.Row("HINEBA", "CASE-SPEC018", "1.0000"),
                AlphaInventoryTestData.Row("HINEBA", "case-spec018", "2.0000")]));
            Require(await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM HINEBA.ALPHA_INVENTARIO_STAGING WHERE ProductoAlphaId IN (N'CASE-SPEC018',N'case-spec018')") == 2,
                "Las claves ordinales se fusionaron.");
            Console.WriteLine("PASS SQL: claves que difieren en mayúsculas permanecen distintas.");

            var biProducts = Enumerable.Range(1, 102).Select(index => BiProduct(index)).ToList();
            // Filas cargadas antes de SPEC 021 conservan Clase NULL. Si los demás
            // valores no cambian, el MERGE debe actualizar sólo esa columna.
            await db.ExecuteAsync("""
                DECLARE @LegacyBiId table(IdImportacion bigint);
                INSERT HINEBA.ALPHA_INVENTARIO_IMPORTACION
                    (NombreArchivo,HashSHA256,UrlAcceso,UrlModulo,PeriodoAlpha,Estado,TotalLineasDetectadas,TotalRecibidas,TipoCarga)
                OUTPUT inserted.IdImportacion INTO @LegacyBiId
                VALUES (N'legacy-bi-null-class.html',REPLICATE('9',64),N'https://local.invalid/',N'https://local.invalid/',
                        N'fixture',N'Completada',1,1,N'ALMACEN_BI');
                INSERT HINEBA.ALPHA_INVENTARIO_BI_STAGING
                    (IdImportacion,NumeroLinea,Almacen,Codigo,Descripcion,Clase,Cantidad,CostoRegularUnitario)
                SELECT IdImportacion,1,N'HINEBA',@Codigo,@Descripcion,NULL,@Cantidad,@CostoRegularUnitario
                FROM @LegacyBiId;
                """, new { biProducts[0].Codigo, biProducts[0].Descripcion,
                    biProducts[0].Cantidad, biProducts[0].CostoRegularUnitario });
            await db.ExecuteAsync("""
                INSERT INVENTORY.Products(ProductId,GeneralCompanyId,ProductFamilyId,PartCode)
                VALUES (1,'F0710ED6-B1D7-F111-BF5B-000D3AFBE155',1,@Code1),
                       (2,'F0710ED6-B1D7-F111-BF5B-000D3AFBE155',1,@Code2),
                       (3,'F0710ED6-B1D7-F111-BF5B-000D3AFBE155',2,@Code3);
                """, new { Code1 = biProducts[0].Codigo, Code2 = biProducts[1].Codigo, Code3 = biProducts[2].Codigo });
            var biRequest = BiRequest(biProducts, new string('B', 64));
            var biLoaded = await Post(host.Client, biRequest);
            Require(biLoaded.TotalRecibidas == 102 && !biLoaded.EsDuplicada && biLoaded.TipoCarga == "ALMACEN_BI",
                "Importación BI de más de un lote no fue confirmada correctamente.");
            Require(await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM HINEBA.ALPHA_INVENTARIO_BI_STAGING") == 102,
                "No se almacenaron todos los productos BI en la proyección nueva.");
            Require(biLoaded.Diagnostico?.Contains("conflicto cabeceras=1", StringComparison.Ordinal) == true
                && biLoaded.Diagnostico.Contains("códigos sin producto=99", StringComparison.Ordinal),
                "La respuesta BI no informó cabecera conflictiva y códigos sin producto.");
            Require(await db.QuerySingleAsync<decimal>("SELECT GeneralQuantity FROM INVENTORY.ProductsFamilies WHERE ProductFamilyId=1") == 77m,
                "La cabecera con cantidades de Clase/códigos en conflicto debió conservarse.");
            Require(await db.QuerySingleAsync<decimal>("SELECT GeneralQuantity FROM INVENTORY.ProductsFamilies WHERE ProductFamilyId=2") == biProducts[2].Cantidad,
                "La cabecera inequívoca no recibió la cantidad BI decimal.");
            Require(await db.QuerySingleAsync<string>("SELECT Clase FROM HINEBA.ALPHA_INVENTARIO_BI_STAGING WHERE Codigo=@Codigo", new { Codigo = biProducts[0].Codigo }) == "ACCE",
                "El MERGE BI no actualizó la Clase NULL heredada.");
            Require(await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM HINEBA.ALPHA_INVENTARIO_BI_STAGING WHERE Clase IS NULL") == 0,
                "La carga BI dejó una Clase NULL en la fila histórica coincidente.");
            var biSnapshot = await BiSnapshot(db);
            var biDuplicate = await Post(host.Client, biRequest);
            Require(biDuplicate.EsDuplicada && biDuplicate.TipoCarga == "ALMACEN_BI" && biSnapshot == await BiSnapshot(db),
                "La repetición de hash BI no debe cambiar staging.");
            var sameBi = await Post(host.Client, BiRequest(biProducts, new string('C', 64)));
            Require(!sameBi.EsDuplicada && biSnapshot == await BiSnapshot(db),
                "Una captura BI idéntica no debe cambiar IdImportacion, NumeroLinea ni fechas.");

            var changedBiProducts = new List<AlphaInventoryBiProductRequest>
            {
                new() { NumeroLinea = 1, Almacen = "HINEBA", Codigo = biProducts[0].Codigo,
                    Descripcion = biProducts[0].Descripcion + " modificado", Clase = "ACEI", Cantidad = 9.00000001m,
                    CostoRegularUnitario = 7.10000001m }
            };
            var changedBi = await Post(host.Client, BiRequest(changedBiProducts, new string('D', 64)));
            var changedRow = await db.QuerySingleAsync<BiStoredRow>("SELECT IdImportacion,Descripcion,Clase,Cantidad,CostoRegularUnitario FROM HINEBA.ALPHA_INVENTARIO_BI_STAGING WHERE Almacen=N'HINEBA' AND Codigo=@Codigo", new { Codigo = biProducts[0].Codigo });
            Require(changedRow.IdImportacion == changedBi.IdImportacion && changedRow.Descripcion.EndsWith("modificado", StringComparison.Ordinal)
                && changedRow.Clase == "ACEI" && changedRow.Cantidad == 9.00000001m && changedRow.CostoRegularUnitario == 7.10000001m,
                "MERGE BI no actualizó Clase/producto y su IdImportacion ante un cambio.");
            Require(await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM HINEBA.ALPHA_INVENTARIO_BI_STAGING") == 102,
                "El MERGE BI duplicó un producto o borró productos ausentes.");
            Console.WriteLine("PASS SQL/API BI: lote 102 filas, hash duplicado, repetición idéntica sin UPDATE y cambio condicional de descripción/cantidad/costo/IdImportacion.");

            var rollbackBi = Enumerable.Range(1, 101).Select(index => BiProduct(index, "BI-ROLL-")).ToList();
            var lastRollbackBi = rollbackBi[^1];
            rollbackBi[^1] = new AlphaInventoryBiProductRequest
            {
                NumeroLinea = lastRollbackBi.NumeroLinea, Almacen = lastRollbackBi.Almacen,
                Codigo = lastRollbackBi.Codigo, Descripcion = lastRollbackBi.Descripcion, Clase = lastRollbackBi.Clase,
                Cantidad = 1.000000001m, CostoRegularUnitario = lastRollbackBi.CostoRegularUnitario
            };
            var rollbackBiRequest = BiRequest(rollbackBi, new string('E', 64));
            var beforeBiRollback = await BiSnapshot(db);
            var biHeadersBefore = await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM HINEBA.ALPHA_INVENTARIO_IMPORTACION");
            await ExpectSqlError(() => repository.ImportAsync(rollbackBiRequest, CancellationToken.None), 51916);
            Require(beforeBiRollback == await BiSnapshot(db)
                && biHeadersBefore == await db.QuerySingleAsync<int>("SELECT COUNT(*) FROM HINEBA.ALPHA_INVENTARIO_IMPORTACION"),
                "Error BI en el segundo lote no revirtió cabecera y primeras 100 filas.");
            Console.WriteLine("PASS atomicidad BI: rechazo de escala inválida en lote 2 revierte ambos lotes y cabecera.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"FAIL fixture SQL local: {ex.GetType().Name}: {ex.Message}");
            return 1;
        }
        finally
        {
            SqlConnection.ClearAllPools();
            if (created)
            {
                // Nombre generado por este proceso y destino local constante; nunca acepta nombre/destino del usuario.
                if (!Regex.IsMatch(dbName, @"\AAlphaBotSpec018_[a-f0-9]{32}\z")) throw new InvalidOperationException("Destino de limpieza inválido.");
                await using var cleanup = new SqlConnection(masterString);
                await cleanup.OpenAsync();
                await cleanup.ExecuteAsync($"ALTER DATABASE [{dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{dbName}];");
                Console.WriteLine("PASS limpieza: eliminada únicamente la base temporal creada por este harness.");
            }
        }
    }

    private static string ConnectionString(string database) => new SqlConnectionStringBuilder
        { DataSource = Server, InitialCatalog = database, IntegratedSecurity = true, TrustServerCertificate = true, ConnectTimeout = 30 }.ConnectionString;

    private static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) return directory.FullName;
        throw new DirectoryNotFoundException();
    }

    private static async Task ExecuteScript(SqlConnection db, string filename, bool apply)
    {
        var script = File.ReadAllText(Path.Combine(Root(), "Database", "Scripts", "Migrations", filename))
            .Replace("@ConfirmarDestinoStage bit = 0", "@ConfirmarDestinoStage bit = 1")
            .Replace("@ConfirmarRespaldoVerificado bit = 0", "@ConfirmarRespaldoVerificado bit = 1");
        if (apply) script = script.Replace("@AplicarCambios bit = 0", "@AplicarCambios bit = 1");
        foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            if (!string.IsNullOrWhiteSpace(batch)) await db.ExecuteAsync(batch, commandTimeout: 120);
    }

    private static async Task ExecuteSpec021Script(SqlConnection db, string filename)
    {
        var script = File.ReadAllText(Path.Combine(Root(), "specs", "021-alphabot-alphaenvia-cantidadclase", "sql", filename))
            .Replace("@Spec021AllowLocalTest bit=0", "@Spec021AllowLocalTest bit=1", StringComparison.Ordinal);
        foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            if (!string.IsNullOrWhiteSpace(batch)) await db.ExecuteAsync(batch, commandTimeout: 120);
    }

    private static AlphaInventoryImportRequest Request(string[] originals, string? hash = null) => new()
    {
        NombreArchivo = "fixture-local.txt", HashSha256 = hash ?? Convert.ToHexString(SHA256.HashData(Encoding.GetEncoding(1252).GetBytes(string.Join("\r\n", originals)))),
        UrlAcceso = "https://hineba.alphaerponline.mx/web/", UrlModulo = "https://hineba.alphaerponline.mx/web/InventarioFisico.aspx",
        PeriodoAlpha = "fixture-local", TotalLineas = originals.Length,
        Lineas = originals.Select((line, index) =>
        {
            var expected = AlphaInventoryTestData.Oracle(line);
            Require(AlphaInventoryLineParser.TryParse(line, out var parsed, out _), "Lector compartido rechazó fuente válida.");
            Require(expected.Warehouse == parsed!.Warehouse && expected.Product == parsed.Product && expected.Quantity == parsed.Quantity, "Lector y oráculo discrepan.");
            return new AlphaInventoryLineRequest { NumeroLinea = index + 1, Almacen = parsed.Warehouse,
                ProductoAlphaId = parsed.Product, ExistenciaFisica = parsed.Quantity, LineaOriginal = line };
        }).ToList()
    };

    private static AlphaInventoryBiProductRequest BiProduct(int number, string prefix = "BI-") => new()
    {
        NumeroLinea = number, Almacen = "HINEBA", Codigo = $"{prefix}{number:D4}",
        Descripcion = $"Producto de prueba {number}", Clase = "ACCE", Cantidad = number + 0.12500001m,
        CostoRegularUnitario = 5.20000001m
    };

    private static AlphaInventoryImportRequest BiRequest(List<AlphaInventoryBiProductRequest> products, string hash) => new()
    {
        TipoCarga = "ALMACEN_BI", NombreArchivo = "AlmacenBI.html", HashSha256 = hash,
        UrlAcceso = "https://hineba.alphaerponline.mx/web/",
        UrlModulo = "https://hineba.alphaerponline.mx/web/ConsultaInteligente.aspx",
        PeriodoAlpha = "fixture local", TotalLineas = products.Count, Lineas = [], ProductosBi = products
    };

    private static DataTable Table(IEnumerable<AlphaInventoryLineRequest> rows)
    {
        var table = new DataTable();
        table.Columns.Add("NumeroLinea", typeof(int)); table.Columns.Add("Almacen", typeof(string));
        table.Columns.Add("ProductoAlphaId", typeof(string)); table.Columns.Add("ExistenciaFisica", typeof(decimal));
        table.Columns.Add("LineaOriginal", typeof(string));
        foreach (var row in rows) table.Rows.Add(row.NumeroLinea, row.Almacen, row.ProductoAlphaId, row.ExistenciaFisica, row.LineaOriginal);
        return table;
    }

    private static async Task AssertSqlParser(SqlConnection db, List<AlphaInventoryLineRequest> rows)
    {
        var parsed = (await db.QueryAsync<ParsedRow>("SELECT l.NumeroLinea,p.* FROM @Lote l CROSS APPLY HINEBA.FN_PARSE_ALPHA_INVENTARIO(l.LineaOriginal) p ORDER BY l.NumeroLinea",
            new { Lote = Table(rows).AsTableValuedParameter("HINEBA.TVP_ALPHA_INVENTARIO_STAGING") })).ToList();
        Require(parsed.Count == rows.Count, "SQL perdió filas.");
        for (var index = 0; index < rows.Count; index++)
        {
            var expected = AlphaInventoryTestData.Oracle(rows[index].LineaOriginal);
            var sql = parsed[index];
            Require(sql.EsValida && sql.NumeroLinea == rows[index].NumeroLinea && sql.Almacen == expected.Warehouse
                && sql.ProductoAlphaId == expected.Product && sql.CantidadOrigen == expected.Source && sql.ExistenciaFisica == expected.Quantity,
                $"SQL no coincide en fila {rows[index].NumeroLinea}.");
        }
    }

    private static async Task AssertStored(SqlConnection db, string[] originals)
    {
        var actual = (await db.QueryAsync<ParsedRow>("SELECT Almacen,ProductoAlphaId,ExistenciaFisica FROM HINEBA.ALPHA_INVENTARIO_STAGING"))
            .ToDictionary(row => (row.Almacen, row.ProductoAlphaId));
        Require(actual.Count == originals.Length, "Número de claves guardadas distinto del esperado en fixture vacío.");
        foreach (var line in originals)
        {
            var oracle = AlphaInventoryTestData.Oracle(line);
            Require(actual.TryGetValue((oracle.Warehouse, oracle.Product), out var row) && row.ExistenciaFisica == oracle.Quantity,
                "Una clave/cantidad persistida no coincide con el oráculo independiente.");
        }
    }

    private static async Task<string> Snapshot(SqlConnection db) => string.Concat(await db.QueryAsync<string>(
        "SELECT * FROM HINEBA.ALPHA_INVENTARIO_STAGING ORDER BY IdStaging FOR JSON PATH"));

    private static async Task<string> BiSnapshot(SqlConnection db) => string.Concat(await db.QueryAsync<string>(
        "SELECT * FROM HINEBA.ALPHA_INVENTARIO_BI_STAGING ORDER BY IdStaging FOR JSON PATH"));

    private static async Task<AlphaInventoryImportResponse> Post(HttpClient client, AlphaInventoryImportRequest request)
    {
        using var response = await client.PostAsJsonAsync("/api/rag/inventory/alpha/import", request);
        Require(response.StatusCode == HttpStatusCode.OK, $"HTTP import falló con {(int)response.StatusCode}.");
        return (await response.Content.ReadFromJsonAsync<AlphaInventoryImportResponse>())!;
    }

    private static async Task ExpectSqlError(Func<Task> action, int number)
    {
        try { await action(); }
        catch (SqlException ex) when (ex.Number == number) { return; }
        throw new InvalidOperationException($"Se esperaba error SQL {number}.");
    }

    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }

    private sealed class ParsedRow
    {
        public int NumeroLinea { get; set; }
        public bool EsValida { get; set; }
        public string Almacen { get; set; } = "";
        public string ProductoAlphaId { get; set; } = "";
        public decimal CantidadOrigen { get; set; }
        public decimal ExistenciaFisica { get; set; }
    }

    private sealed class BiStoredRow
    {
        public long IdImportacion { get; set; }
        public string Descripcion { get; set; } = "";
        public string Clase { get; set; } = "";
        public decimal Cantidad { get; set; }
        public decimal CostoRegularUnitario { get; set; }
    }
}
