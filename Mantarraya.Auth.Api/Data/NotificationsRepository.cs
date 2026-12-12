using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data
{
    public sealed class NotificationsRepository
    {
        private readonly string _connectionString;
        private readonly string _getUserFcmTokensProcedure;
        private readonly string _getNotificationRecipientsByActionProcedure;

        public NotificationsRepository(IConfiguration config)
        {
            _connectionString = config["Sql:ConnectionString"]
                ?? config.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Missing Sql:ConnectionString configuration.");

            _getUserFcmTokensProcedure = config["Notifications:GetUserFcmTokensStoredProcedure"]
                ?? "[security].[DeviceRegistrations_GetActiveFcmTokensByUser]";

            _getNotificationRecipientsByActionProcedure = config["Notifications:GetNotificationRecipientsByActionStoredProcedure"]
                ?? "[security].[User_GetNotificationRecipientsByAction]";
        }

        public async Task<IReadOnlyList<DeviceRegistrationRow>> GetActiveFcmTokensByUserAsync(Guid userId)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@UserId", userId, DbType.Guid);

            var rows = await connection.QueryAsync<DeviceRegistrationRow>(
                _getUserFcmTokensProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);

            return rows
                .GroupBy(x => x.PushToken, StringComparer.Ordinal)
                .Select(x => x.First())
                .ToList();
        }

        public async Task<NotificationRecipientsByActionResult> GetNotificationRecipientsByActionAsync(string accion)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@accion", accion, DbType.String);

            using var multi = await connection.QueryMultipleAsync(
                _getNotificationRecipientsByActionProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);

            var users = (await multi.ReadAsync<NotificationRecipientRow>()).AsList();
            var message = await multi.ReadFirstOrDefaultAsync<NotificationActionMessageRow>();

            return new NotificationRecipientsByActionResult(
                users,
                message?.Accion ?? accion,
                message?.Mensaje ?? string.Empty);
        }

        public sealed class DeviceRegistrationRow
        {
            public int Id { get; set; }
            public Guid UserId { get; set; }
            public string InstallationId { get; set; } = string.Empty;
            public string PushToken { get; set; } = string.Empty;
            public string Platform { get; set; } = string.Empty;
            public string? AppVersion { get; set; }
        }

        public sealed class NotificationRecipientRow
        {
            public Guid UserId { get; set; }
        }

        public sealed class NotificationActionMessageRow
        {
            public string Accion { get; set; } = string.Empty;
            public string Mensaje { get; set; } = string.Empty;
        }

        public sealed record NotificationRecipientsByActionResult(
            IReadOnlyList<NotificationRecipientRow> Users,
            string Accion,
            string Mensaje);
    }
}
