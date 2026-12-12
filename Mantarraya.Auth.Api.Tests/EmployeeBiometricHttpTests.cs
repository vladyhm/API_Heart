using System.Net;
using System.Text.Json;

internal static class EmployeeBiometricHttpTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("SPEC005 POST rejects invalid JSON before consultation", InvalidBodies),
        ("SPEC005 GET and POST share five states and error responses", Parity)
    ];

    private static void InvalidBodies()
    {
        using var host = new ApiHttpHarness();
        foreach (var body in new string?[] { null, "null", "{", "{}", "{\"employeeId\":null}", "{\"employeeId\":\"1\"}", "{\"employeeId\":true}", "{\"employeeId\":1.2}", "{\"employeeId\":9223372036854775808}", "{\"employeeId\":0}", "{\"employeeId\":-1}" })
        {
            using var response = host.Post(body);
            Check(response.StatusCode == HttpStatusCode.BadRequest, $"Invalid body expected 400, got {response.StatusCode}");
        }
        using var media = host.Post("{\"employeeId\":1}", "text/plain");
        Check(media.StatusCode == HttpStatusCode.UnsupportedMediaType, "Expected 415");
        Check(host.Repository.Reads == 0, "Invalid requests reached repository");
    }

    private static void Parity()
    {
        using var host = new ApiHttpHarness();
        foreach (var status in new string?[] { null, "PENDING", "FAILED", "ENROLLING", "ENROLLED", "INVALID" })
        {
            host.Repository.Status = status;
            using var get = host.Client.GetAsync("/api/rag-turnno/employees/1/biometric-status").GetAwaiter().GetResult();
            using var post = host.Post("{\"employeeId\":1}");
            Check(get.StatusCode == post.StatusCode, "Status differs");
            var a = JsonDocument.Parse(get.Content.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement;
            var b = JsonDocument.Parse(post.Content.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement;
            if (get.IsSuccessStatusCode)
            {
                Check(a.GetRawText() == b.GetRawText(), "Responses differ");
                Check(b.GetProperty("canEnroll").GetBoolean() == (status is null or "PENDING" or "FAILED"), "Incorrect canEnroll");
            }
            else Check(a.GetProperty("code").GetString() == b.GetProperty("code").GetString(), "Error differs");
        }
        host.Repository.Missing = true;
        using var missing = host.Post("{\"employeeId\":1}");
        Check(missing.StatusCode == HttpStatusCode.NotFound, "Expected missing 404");
        host.Repository.Missing = false;
        host.Repository.Fail = true;
        using var failure = host.Post("{\"employeeId\":1}");
        Check(failure.StatusCode == HttpStatusCode.InternalServerError, "Expected failure 500");
        host.Repository.Fail = false;
        host.Repository.Status = null;
        using var maximum = host.Post("{\"employeeId\":9223372036854775807}");
        Check(maximum.IsSuccessStatusCode, "Maximum bigint rejected");
    }
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
}
