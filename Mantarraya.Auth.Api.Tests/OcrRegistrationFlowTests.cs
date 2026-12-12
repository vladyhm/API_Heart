using System.Net;
using System.Text.Json;

internal static class OcrRegistrationFlowTests
{
    public static IEnumerable<(string Name, Action Test)> All => new[]
    {
        ("OCR HTTP partial identity rejects incomplete then accepts manually completed identity", (Action)Flow)
    };
    private static void Flow()
    {
        var repo = new EmployeePhoneTests.Employees();
        using var host = DocumentOcrHttpTests.Host("NOMBRE\nPRUEBA\nSINTETICA\nPERSONA", employees: repo);
        using var ocr = DocumentOcrHttpTests.Post(host);
        using var json = JsonDocument.Parse(ocr.Content.ReadAsStringAsync().Result);
        EmployeePhoneTests.Check(json.RootElement.GetProperty("requiereRevision").GetBoolean(), "Partial OCR must flag review");
        using var incomplete = EmployeePhoneTests.Register(host, null, "\"nombre\":\"PERSONA\",\"primerApellido\":\"PRUEBA\"");
        EmployeePhoneTests.Check(incomplete.StatusCode == HttpStatusCode.BadRequest && repo.Calls == 0, "Incomplete identity must not persist");
        using var complete = EmployeePhoneTests.Register(host, "\"(012)345-6789\"");
        EmployeePhoneTests.Check(complete.StatusCode == HttpStatusCode.Created && repo.Calls == 1 && repo.Last!.Telefono == "0123456789", "Completed identity must reach registration once");
        // Repository is simulated. No claim of SQL persistence or posterior read.
    }
}
