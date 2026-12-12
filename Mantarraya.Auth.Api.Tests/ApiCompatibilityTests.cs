using System.Net;
using System.Text.Json;

internal static class ApiCompatibilityTests
{
    public static IEnumerable<(string Name, Action Test)> All => new[]
    {
        ("API Swagger and legacy registration remain compatible with additive phone", (Action)Contracts)
    };
    private static void Contracts()
    {
        using var host = new ApiHttpHarness(employees: new EmployeePhoneTests.Employees());
        using var legacy = EmployeePhoneTests.Register(host, null);
        EmployeePhoneTests.Check(legacy.StatusCode == HttpStatusCode.Created, "Old client omitting phone must create");
        using var schema = JsonDocument.Parse(host.Client.GetStringAsync("/swagger/RAG-TURNNO/swagger.json").Result);
        var paths = schema.RootElement.GetProperty("paths");
        EmployeePhoneTests.Check(paths.GetProperty("/api/rag-turnno/employees/{employeeId}/biometric-status").TryGetProperty("get", out _) &&
            paths.GetProperty("/api/rag-turnno/employees/biometric-status").TryGetProperty("post", out _), "Both biometric contracts must remain");
        var request = schema.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("RegisterEmployeeRequest");
        EmployeePhoneTests.Check(request.GetProperty("properties").GetProperty("telefono").GetProperty("type").GetString() == "string", "Swagger must expose textual phone");
        EmployeePhoneTests.Check(request.GetProperty("properties").GetProperty("telefono").GetProperty("nullable").GetBoolean(), "Swagger phone must be nullable");
        using var authSchema = JsonDocument.Parse(host.Client.GetStringAsync("/swagger/Auth/swagger.json").Result);
        var authPaths = authSchema.RootElement.GetProperty("paths");
        foreach (var action in new[] { "login", "refresh", "logout" })
            EmployeePhoneTests.Check(authPaths.GetProperty("/api/Auth/" + action).TryGetProperty("post", out _), "Auth route must remain compatible");
        var login = authSchema.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("LoginRequest").GetProperty("properties");
        EmployeePhoneTests.Check(login.GetProperty("applicationCode").GetProperty("type").GetString() == "string" && login.TryGetProperty("userName", out _) && login.TryGetProperty("password", out _), "Login input fields must remain compatible");
    }
}
