using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Mantarraya.Auth.Api.Models;

namespace Mantarraya.Auth.Api.Data
{
    public class PartsRepository
    {
        private readonly string _connectionString;

        static PartsRepository()
        {
            // Allow mapping DB columns like part_id -> PartId.
            DefaultTypeMap.MatchNamesWithUnderscores = true;
        }

        public PartsRepository(IConfiguration config)
        {
            _connectionString = config["Sql:ConnectionString"]
                ?? config.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Missing Sql:ConnectionString configuration.");
        }

        public async Task<IReadOnlyList<PartDocument>> GetPartsAsync(
            int top,
            DateTime? updatedSinceUtc,
            bool onlyActive,
            bool orderByPartIdDesc)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@Top", top, DbType.Int32);
            parameters.Add("@UpdatedSinceUtc", updatedSinceUtc, DbType.DateTime2);
            parameters.Add("@OnlyActive", onlyActive, DbType.Boolean);
            parameters.Add("@OrderByPartIdDesc", orderByPartIdDesc, DbType.Boolean);

            var results = await connection.QueryAsync<PartDocument>(
                "[REFA].[GetPartsToIA]",
                parameters,
                commandType: CommandType.StoredProcedure);

            return results.AsList();
        }
    }
}
