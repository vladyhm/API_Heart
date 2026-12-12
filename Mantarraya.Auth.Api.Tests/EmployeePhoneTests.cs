using System.Net;
using System.Text;
using System.Text.Json;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;

internal static class EmployeePhoneTests
{
    public static IEnumerable<(string Name, Action Test)> All => new[]
    {
        ("Phone HTTP validates textual values and preserves leading zero", (Action)ValidateValues),
        ("Phone HTTP rejects JSON types locally without changing other errors", (Action)ValidateTypes),
        ("Phone HTTP preserves duplicate and failure responses", (Action)DuplicateAndFailure)
    };
    internal const string Identity = "\"nombre\":\"PERSONA\",\"primerApellido\":\"PRUEBA\",\"curp\":\"AAAA900101HAAAAA00\",\"fechaNacimiento\":\"1990-01-01\"";
    internal static HttpResponseMessage Register(ApiHttpHarness host, string? phone, string identity = Identity) =>
        host.Client.PostAsync("/api/rag-turnno/register-employee", new StringContent("{" + identity +
            (phone is null ? "" : ",\"telefono\":" + phone) + "}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
    private static void ValidateValues()
    {
        var repository = new Employees();
        using var host = new ApiHttpHarness(employees: repository);
        foreach (var value in new[] { "\"(012) 345-6789\"", "\"0123456789\"", "null", "\"\"", "\"   \"", null })
        {
            using var response = Register(host, value);
            Check(response.StatusCode == HttpStatusCode.Created, "Valid optional phone must create");
            var phone = typeof(RegisterEmployeeRequest).GetProperty("Telefono")?.GetValue(repository.Last!) as string;
            Check(phone == (value?.Contains("012") == true ? "0123456789" : null), "Normalized phone was not passed correctly");
        }
        var calls = repository.Calls;
        foreach (var value in new[] { "\"---()\"", "\"123456789\"", "\"+520123456789\"", "\"０１２３４５６７８９\"", "\"012345678x\"", "\"01234567890\"", "\"\\t\"" })
        {
            using var response = Register(host, value);
            Check400(response);
        }
        Check(repository.Calls == calls, "Invalid phone must not reach persistence");
    }
    private static void ValidateTypes()
    {
        var repository = new Employees();
        using var host = new ApiHttpHarness(employees: repository);
        foreach (var value in new[] { "1234567890", "true", "[]", "{}" })
        {
            using var response = Register(host, value);
            Check400(response);
        }
        Check(repository.Calls == 0, "Incorrect phone type must not call repository");
        using var other = Register(host, "null", Identity.Replace("\"PERSONA\"", "123"));
        Check(other.StatusCode == HttpStatusCode.BadRequest, "Other binding errors still reject");
        using var body = JsonDocument.Parse(other.Content.ReadAsStringAsync().Result);
        Check(body.RootElement.TryGetProperty("errors", out _), "Other fields keep ProblemDetails");
    }
    private static void DuplicateAndFailure()
    {
        var repository = new Employees { Code = 1 };
        using var host = new ApiHttpHarness(employees: repository);
        using var duplicate = Register(host, "\"0123456789\"");
        Check(duplicate.StatusCode == HttpStatusCode.OK, "Duplicate must preserve HTTP 200");
        using var invalidDuplicate = Register(host, "\"---\"");
        Check400(invalidDuplicate);
        Check(repository.Calls == 1, "Invalid duplicate must reject before repository");
        repository.Code = -1;
        using var failure = Register(host, "null");
        Check(failure.StatusCode == HttpStatusCode.InternalServerError, "Persistence failure maps to 500");
    }
    internal static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Check400(HttpResponseMessage response)
    {
        Check(response.StatusCode == HttpStatusCode.BadRequest, "Invalid phone must return 400");
        using var json = JsonDocument.Parse(response.Content.ReadAsStringAsync().Result);
        Check(json.RootElement.TryGetProperty("resultCode", out var code) && code.GetInt32() == 2, "Invalid phone must return resultCode 2");
    }
    internal sealed class Employees : TurnnoEmployeesRepository
    {
        public Employees() : base(null!) { }
        public int Calls;
        public int Code;
        public RegisterEmployeeRequest? Last;
        public override Task<RegisterEmployeeResponse> RegisterEmployeeAsync(RegisterEmployeeRequest request, DateOnly birthDate, CancellationToken cancellationToken)
        {
            Calls++;
            Last = request;
            return Task.FromResult(new RegisterEmployeeResponse { EmployeeId = Code == -1 ? null : 42, ResultCode = Code, ResultMessage = "Synthetic result" });
        }
    }
}
