using System.Data;
using Dapper;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data
{
    public class TurnnoEmployeesRepository
    {
        private const string SqlConnectionSecretName = "sql-default-connection";
        private const string RegisterEmployeeProcedure = "[TURNNO].[RegisterEmployee]";

        private readonly ISecretProvider _secretProvider;

        public TurnnoEmployeesRepository(ISecretProvider secretProvider)
        {
            _secretProvider = secretProvider;
        }

        public virtual async Task<RegisterEmployeeResponse> RegisterEmployeeAsync(
            RegisterEmployeeRequest request,
            DateOnly birthDate,
            CancellationToken cancellationToken)
        {
            var connectionString = await _secretProvider.GetSecretAsync(SqlConnectionSecretName, cancellationToken);
            await using var connection = new SqlConnection(connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@FirstName", request.Nombre?.Trim(), DbType.String, size: 100);
            parameters.Add("@FirstLastName", request.PrimerApellido?.Trim(), DbType.String, size: 100);
            parameters.Add("@SecondLastName", string.IsNullOrWhiteSpace(request.SegundoApellido) ? null : request.SegundoApellido.Trim(), DbType.String, size: 100);
            parameters.Add("@Curp", request.Curp?.Trim().ToUpperInvariant(), DbType.AnsiStringFixedLength, size: 18);
            parameters.Add("@BirthDate", birthDate.ToDateTime(TimeOnly.MinValue), DbType.Date);
            parameters.Add("@Phone", request.Telefono, DbType.String, size: -1);

            var command = new CommandDefinition(
                RegisterEmployeeProcedure,
                parameters,
                commandType: CommandType.StoredProcedure,
                cancellationToken: cancellationToken);

            var result = await connection.QuerySingleOrDefaultAsync<RegisterEmployeeProcedureResult>(command);
            if (result is null)
            {
                return new RegisterEmployeeResponse
                {
                    EmployeeId = null,
                    ResultCode = -1,
                    ResultMessage = "El registro no devolvio resultado."
                };
            }

            return new RegisterEmployeeResponse
            {
                EmployeeId = result.EmployeeId,
                ResultCode = result.ResultCode,
                ResultMessage = result.ResultMessage ?? string.Empty
            };
        }

        private sealed class RegisterEmployeeProcedureResult
        {
            public long? EmployeeId { get; set; }
            public int ResultCode { get; set; }
            public string? ResultMessage { get; set; }
        }
    }
}
