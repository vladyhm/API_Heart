using System.Data;
using Dapper;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public sealed class RoleScreenLinkRepository
{
    private readonly string _connectionString;

    public RoleScreenLinkRepository(IConfiguration configuration)
    {
        _connectionString = configuration["Sql:ConnectionString"] ?? configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Missing SQL configuration for role screen link.");
    }

    private SqlConnection CreateConnection() => new(_connectionString);

    public async Task<IReadOnlyList<RoleScreenLinkRoleOption>> SearchRolesAsync(string? query, int? screenId, int? roleId, CancellationToken ct)
    {
        await using var db = CreateConnection();
        var items = await db.QueryAsync<RoleScreenLinkRoleOption>(new CommandDefinition(
            "MARVIRTUAL.RoleScreenLink_v1",
            new { Action = "SEARCH_ROLES", Query = query?.Trim(), ScreenId = screenId, RoleId = roleId },
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
        return items.AsList();
    }

    public async Task<IReadOnlyList<RoleScreenLinkScreenOption>> SearchScreensAsync(string? query, int? roleId, int? screenId, CancellationToken ct)
    {
        await using var db = CreateConnection();
        var items = await db.QueryAsync<RoleScreenLinkScreenOption>(new CommandDefinition(
            "MARVIRTUAL.RoleScreenLink_v1",
            new { Action = "SEARCH_SCREENS", Query = query?.Trim(), RoleId = roleId, ScreenId = screenId },
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
        return items.AsList();
    }

    public Task<RoleScreenLinkSnapshot?> StatusAsync(RoleScreenLinkRequest request, CancellationToken ct) =>
        GetSnapshotAsync("STATUS", request, ct);

    public Task<RoleScreenLinkSnapshot?> SaveAsync(RoleScreenLinkRequest request, CancellationToken ct) =>
        GetSnapshotAsync("SAVE", request, ct);

    private async Task<RoleScreenLinkSnapshot?> GetSnapshotAsync(string action, RoleScreenLinkRequest request, CancellationToken ct)
    {
        await using var db = CreateConnection();
        return await db.QuerySingleOrDefaultAsync<RoleScreenLinkSnapshot>(new CommandDefinition(
            "MARVIRTUAL.RoleScreenLink_v1",
            new { Action = action, request.RoleId, request.ScreenId },
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }
}
