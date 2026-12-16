using System.Data;
using Dapper;
using Mantarraya.Auth.Api.Models.RuttoCatalog;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public sealed class RuttoCatalogRepository(IConfiguration configuration)
{
    internal async Task<CatalogList<T>> ListAsync<T>(
        CatalogResource resource, CatalogScope scope, string? search, string? estado, CancellationToken ct)
    {
        using var connection = OpenConnection();
        var parameters = new DynamicParameters(scope);
        parameters.Add("Search", search, DbType.String);
        parameters.Add("Estado", estado, DbType.String);
        var items = (await connection.QueryAsync<T>(Command(resource, "List", parameters, ct))).ToArray();
        return new CatalogList<T>(items, items.Length);
    }

    internal async Task<T> SaveAsync<T>(
        CatalogResource resource, CatalogScope scope, long? id, object values, CancellationToken ct)
    {
        using var connection = OpenConnection();
        var parameters = new DynamicParameters(scope);
        parameters.Add("Id", id, DbType.Int64);
        parameters.AddDynamicParams(values);
        return await connection.QuerySingleAsync<T>(Command(resource, "Save", parameters, ct));
    }

    internal async Task DeactivateAsync(CatalogResource resource, CatalogScope scope, long id, CancellationToken ct)
    {
        using var connection = OpenConnection();
        var parameters = new DynamicParameters(scope);
        parameters.Add("Id", id, DbType.Int64);
        await connection.ExecuteAsync(Command(resource, "Deactivate", parameters, ct));
    }

    private SqlConnection OpenConnection() =>
        new(configuration.GetConnectionString("DefaultConnection"));

    private static CommandDefinition Command(
        CatalogResource resource, string action, DynamicParameters parameters, CancellationToken ct) =>
        new($"[RUTTO].[Catalog_{resource}_{action}]", parameters,
            commandTimeout: 15, commandType: CommandType.StoredProcedure, cancellationToken: ct);
}
