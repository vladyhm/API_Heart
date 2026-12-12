using System.Net;
using System.Net.Http.Headers;
using System.Text;

internal static class RagTurnnoAuthorizationTests
{
    public static IEnumerable<(string Name, Action Test)> All => [("SPEC005 signed JWT application policy covers every RAG endpoint", Matrix)];
    private static void Matrix()
    {
        using var host = new ApiHttpHarness();
        var routes = new[] { "employees/1/biometric-status", "employees/biometric-status", "register-employee", "ocr-ine", "face-enrollment-service", "face-detection/identify" };
        foreach (var token in new string?[] { null, "invalid", ApiHttpHarness.Token("TPREFACCIONES", "BF3272BB-B4FF-F011-8330-000D3A6CF769"), ApiHttpHarness.Token("THIRD", Guid.NewGuid().ToString()), ApiHttpHarness.Token(role: "GUEST"), ApiHttpHarness.Token("TURNNO", Guid.NewGuid().ToString()), ApiHttpHarness.Token("OTHER"), ApiHttpHarness.Token(null), ApiHttpHarness.Token(id:null) })
        {
            host.Client.DefaultRequestHeaders.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
            foreach (var route in routes)
            {
                using var request = new HttpRequestMessage(route.Contains("/1/") ? HttpMethod.Get : HttpMethod.Post, "/api/rag-turnno/" + route);
                if (request.Method == HttpMethod.Post) request.Content = route is "ocr-ine" or "face-enrollment-service" or "face-detection/identify"
                    ? new MultipartFormDataContent { { new StringContent("synthetic"), "test" } }
                    : new StringContent("{}", Encoding.UTF8, "application/json");
                using var response = host.Client.SendAsync(request).GetAwaiter().GetResult();
                var expected = token is null or "invalid" ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden;
                if (response.StatusCode != expected) throw new Exception($"{route}: expected {expected}, got {response.StatusCode}");
            }
        }
        if (host.Repository.Reads != 0) throw new Exception("Unauthorized consultation reached repository");
    }
}
