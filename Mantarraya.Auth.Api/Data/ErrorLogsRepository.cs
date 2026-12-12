using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data
{
    public sealed class ErrorLogsRepository
    {
        private readonly string _connectionString;
        private readonly string _saveProcedure;

        public ErrorLogsRepository(IConfiguration config)
        {
            _connectionString = config["Sql:ConnectionString"]
                ?? config.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Missing Sql:ConnectionString configuration.");

            _saveProcedure = config["ErrorLogs:SaveStoredProcedure"]
                ?? "[security].[ErrorLog_Create]";
        }

        public async Task SaveAsync(
            string screen,
            string button,
            string? customError,
            string error,
            string userIdentifier)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@Screen", screen, DbType.String);
            parameters.Add("@Button", button, DbType.String);
            parameters.Add("@CustomError", customError, DbType.String);
            parameters.Add("@Error", error, DbType.String);
            parameters.Add("@UserIdentifier", userIdentifier, DbType.String);

            await connection.ExecuteAsync(
                _saveProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);
        }
    }
}
