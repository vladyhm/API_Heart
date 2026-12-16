using System.Data;
using Dapper;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public sealed class CompanyApplicationLinkRepository
{
    private readonly string _connectionString;

    public CompanyApplicationLinkRepository(IConfiguration configuration)
    {
        _connectionString = configuration["Sql:ConnectionString"] ?? configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Missing SQL configuration for company application link.");
    }

    private SqlConnection CreateConnection() => new(_connectionString);

    public async Task<IReadOnlyList<CompanyApplicationLinkSearchItem>> SearchCompaniesAsync(string query, CancellationToken ct)
    {
        await using var db = CreateConnection();
        var items = await db.QueryAsync<CompanyApplicationLinkSearchItem>(new CommandDefinition(
            "MARVIRTUAL.CompanyApplicationLink_v1", new { Action = "SEARCH_COMPANIES", Query = query.Trim() },
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
        return items.AsList();
    }

    public async Task<IReadOnlyList<CompanyApplicationLinkApplicationItem>> SearchApplicationsAsync(string query, CancellationToken ct)
    {
        await using var db = CreateConnection();
        var items = await db.QueryAsync<CompanyApplicationLinkApplicationItem>(new CommandDefinition(
            "MARVIRTUAL.CompanyApplicationLink_v1", new { Action = "SEARCH_APPLICATIONS", Query = query.Trim() },
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
        return items.AsList();
    }

    public Task<CompanyApplicationLinkSnapshot?> StatusAsync(CompanyApplicationLinkRequest request, CancellationToken ct) =>
        QueryAsync("STATUS", request, ct);

    public Task<CompanyApplicationLinkSnapshot?> SaveAsync(CompanyApplicationLinkRequest request, CancellationToken ct) =>
        QueryAsync("SAVE", request, ct);

    private async Task<CompanyApplicationLinkSnapshot?> QueryAsync(string action, CompanyApplicationLinkRequest request, CancellationToken ct)
    {
        await using var db = CreateConnection();
        return await db.QuerySingleOrDefaultAsync<CompanyApplicationLinkSnapshot>(new CommandDefinition(
            "MARVIRTUAL.CompanyApplicationLink_v1",
            new { Action = action, request.CompanyId, request.ApplicationId },
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }
}
