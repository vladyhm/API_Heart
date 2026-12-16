using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public interface IZonaAzulRepository
{
    Task<ZonaAzulUsuario?> ObtenerAsync(string codigo, bool incluirFotografia, CancellationToken cancellationToken);
}

public sealed class ZonaAzulUsuario
{
    public string Nombre { get; init; } = "";
    public string Telefono { get; init; } = "";
    public string Correo { get; init; } = "";
    public string Direccion { get; init; } = "";
    public bool TieneFotografia { get; init; }
    public byte[]? Fotografia { get; init; }
    public string? FotografiaTipo { get; init; }
}

public sealed class ZonaAzulRepository : IZonaAzulRepository
{
    private readonly string _connectionString;

    public ZonaAzulRepository(IConfiguration configuration)
    {
        _connectionString = configuration["ZonaAzul:ConnectionString"]
            ?? configuration["Sql:ConnectionString"]
            ?? configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Missing SQL configuration for RAG-ZonaAzul.");
    }

    public async Task<ZonaAzulUsuario?> ObtenerAsync(string codigo, bool incluirFotografia, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        var parameters = new DynamicParameters();
        parameters.Add("CodigoRFID", codigo, DbType.AnsiString, size: 128);
        parameters.Add("IncluirFotografia", incluirFotografia, DbType.Boolean);
        return await connection.QuerySingleOrDefaultAsync<ZonaAzulUsuario>(new CommandDefinition(
            "ZonaAzul.ObtenerUsuarioPorCodigoRFID",
            parameters,
            commandType: CommandType.StoredProcedure,
            commandTimeout: 15,
            cancellationToken: cancellationToken));
    }
}
