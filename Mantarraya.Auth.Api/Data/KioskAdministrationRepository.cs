using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data;

public interface IKioskAdministrationAccess
{
    Task<bool> CheckAsync(Guid subject,CancellationToken ct);
}
public sealed class KioskAdministrationRepository(IConfiguration configuration):IKioskAdministrationAccess
{
    public async Task<bool> CheckAsync(Guid subject,CancellationToken ct)
    {
        await using var connection=new SqlConnection(configuration.GetConnectionString("DefaultConnection")??throw new InvalidOperationException());
        await connection.OpenAsync(ct);
        return await connection.QuerySingleAsync<bool>(new CommandDefinition("[security].[KioskAdministration_CheckAccess]",
            new{Subject=subject,ApplicationId=Guid.Parse("9CEDF724-D6FE-F011-832E-0022487BBE5D")},commandType:CommandType.StoredProcedure,commandTimeout:5,cancellationToken:ct));
    }
}
