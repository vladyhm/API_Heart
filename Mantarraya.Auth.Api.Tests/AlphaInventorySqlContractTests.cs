internal static class AlphaInventorySqlContractTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("SPEC018 SQL schema contains only Alpha staging objects and required precision", SchemaContract),
        ("SPEC018 SQL procedures enforce transaction, idempotency, and 100-row batches", ProcedureContract),
        ("SPEC018 SQL README declares the safe execution order and boundaries", ReadmeContract)
    ];

    private static string MigrationDirectory => Path.Combine(
        FindRepositoryRoot(), "Database", "Scripts", "Migrations");

    private static void SchemaContract()
    {
        var sql = File.ReadAllText(Path.Combine(MigrationDirectory,
            "20261112_alphabot_alpha_inventory_001_schema.sql"));
        Contains("HINEBA.ALPHA_INVENTARIO_IMPORTACION", sql);
        Contains("HINEBA.ALPHA_INVENTARIO_STAGING", sql);
        Contains("HINEBA.TVP_ALPHA_INVENTARIO_STAGING", sql);
        Contains("HashSHA256 char(64)", sql);
        Contains("ProductoAlphaId nvarchar(62)", sql);
        Contains("ExistenciaFisica decimal(18,4)", sql);
        Contains("LineaOriginal nvarchar(78)", sql);
        Contains("UQ_ALPHA_INVENTARIO_IMPORTACION_HASH", sql);
        Contains("UQ_ALPHA_INVENTARIO_STAGING_ORIGEN", sql);
        Contains("IX_ALPHA_INVENTARIO_STAGING_ALMACEN_PRODUCTO", sql);
        Contains("IF TYPE_ID(N'HINEBA.TVP_ALPHA_INVENTARIO_STAGING') IS NULL", sql);
        False(sql.Contains("INVENTORY.Products", StringComparison.OrdinalIgnoreCase),
            "Schema migration must not alter commercial product tables");
        False(sql.Contains("INVENTORY.StockBalances", StringComparison.OrdinalIgnoreCase),
            "Schema migration must not alter stock balances");
    }

    private static void ProcedureContract()
    {
        var sql = File.ReadAllText(Path.Combine(MigrationDirectory,
            "20261112_alphabot_alpha_inventory_002_procedures.sql"));
        Contains("SP_INICIAR_IMPORTACION_ALPHA_INVENTARIO", sql);
        Contains("SP_RECIBIR_LOTE_ALPHA_INVENTARIO", sql);
        Contains("SP_COMPLETAR_IMPORTACION_ALPHA_INVENTARIO", sql);
        Contains("SP_CONSULTAR_IMPORTACION_ALPHA_INVENTARIO", sql);
        Contains("@Lote HINEBA.TVP_ALPHA_INVENTARIO_STAGING READONLY", sql);
        Contains("@TamanoLote NOT BETWEEN 1 AND 100", sql);
        Contains("@@TRANCOUNT = 0", sql);
        Contains("UPDLOCK, HOLDLOCK, INDEX(UQ_ALPHA_INVENTARIO_IMPORTACION_HASH)", sql);
        Contains("UQ_ALPHA_INVENTARIO_STAGING_ORIGEN", File.ReadAllText(Path.Combine(MigrationDirectory,
            "20261112_alphabot_alpha_inventory_001_schema.sql")));
        Contains("Estado = N'Completada'", sql);
        Contains("Hay combinaciones repetidas de almacén y producto", sql);
        Contains("Latin1_General_100_BIN2", sql);
        Contains("THROW 51822", sql);
        Contains("@@TRANCOUNT = 0", sql);
        False(sql.Contains("INVENTORY.Products", StringComparison.OrdinalIgnoreCase),
            "Alpha procedures must not reconcile commercial products");
        False(sql.Contains("ProductsFamilies", StringComparison.OrdinalIgnoreCase),
            "Alpha procedures must not update product families");
        False(sql.Contains("StockBalances", StringComparison.OrdinalIgnoreCase),
            "Alpha procedures must not update stock balances");
    }

    private static void ReadmeContract()
    {
        var readme = File.ReadAllText(Path.Combine(MigrationDirectory,
            "README_ALPHABOT_ALPHA_INVENTORY.md"));
        var schema = readme.IndexOf("20261112_alphabot_alpha_inventory_001_schema.sql", StringComparison.Ordinal);
        var procedures = readme.IndexOf("20261112_alphabot_alpha_inventory_002_procedures.sql", StringComparison.Ordinal);
        True(schema >= 0 && procedures > schema, "README must state schema before stored procedures");
        Contains("Product Owner ejecuta manualmente", readme);
        Contains("Development y Tester no los ejecutan", readme);
        Contains("No usar producción", readme);
        Contains("una sola conexión y transacción SQL", readme);
    }

    private static string FindRepositoryRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            DirectoryInfo? directory = new(start);
            while (directory is not null)
            {
                foreach (var candidate in new[] { directory.FullName, Path.Combine(directory.FullName, "Hineba") })
                    if (File.Exists(Path.Combine(candidate, "Database", "Scripts", "Migrations",
                            "20261112_alphabot_alpha_inventory_001_schema.sql")))
                        return candidate;
                directory = directory.Parent;
            }
        }

        throw new DirectoryNotFoundException("Could not locate the HINEBA repository root.");
    }

    private static void Contains(string expected, string actual)
    {
        if (!actual.Contains(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Expected contract text was missing: {expected}");
    }

    private static void True(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void False(bool condition, string message) => True(!condition, message);
}
