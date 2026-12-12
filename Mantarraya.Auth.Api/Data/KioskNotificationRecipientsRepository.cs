using System.Data;
using Dapper;
using Mantarraya.Auth.Api.Models.Turnno;
using Microsoft.Data.SqlClient;
namespace Mantarraya.Auth.Api.Data;
public interface IKioskNotificationRecipientsRepository
{
    Task<IReadOnlyList<KioskNotificationRecipient>> GetAsync(CancellationToken ct);
}
public sealed class KioskNotificationRecipientsRepository(IConfiguration configuration):IKioskNotificationRecipientsRepository
{
    public async Task<IReadOnlyList<KioskNotificationRecipient>> GetAsync(CancellationToken ct)
    {
        await using var c=new SqlConnection(configuration.GetConnectionString("DefaultConnection")??throw new InvalidOperationException());await c.OpenAsync(ct);
        return (await c.QueryAsync<KioskNotificationRecipient>(new CommandDefinition("[security].[KioskAdministration_GetNotificationRecipients]",new{ApplicationId=Guid.Parse("9CEDF724-D6FE-F011-832E-0022487BBE5D")},commandType:CommandType.StoredProcedure,commandTimeout:5,cancellationToken:ct))).ToArray();
    }
}
