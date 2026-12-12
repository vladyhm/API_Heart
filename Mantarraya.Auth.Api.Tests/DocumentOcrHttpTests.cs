using System.Net;
using System.Text;
using System.Text.Json;
using Mantarraya.Auth.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;

internal static class DocumentOcrHttpTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("SPEC005 OCR multipart supports legacy INE and explicit document selector", Selectors),
        ("SPEC005 OCR rejects invalid files and total multipart overhead", Files),
        ("SPEC005 OCR preserves upstream errors and timeout responses", Errors),
        ("SPEC005 partial OCR cannot register incomplete identity", IncompleteRegistration),
        ("SPEC005 Swagger preserves GET and documents additive POST OCR contracts", Swagger)
    ];
    private const string Ine = "NOMBRE\nPRUEBA\nSINTETICA\nPERSONA\nCURP TEST900101HDFABC09\nFECHA DE NACIMIENTO 01/01/1990";
    internal static ApiHttpHarness Host(string text = Ine, int status = 200, Mantarraya.Auth.Api.Data.TurnnoEmployeesRepository? employees = null) => new(new IneOcrService(
        new(new FixedHttpClientFactory(new HttpClient(new ReadHandler(text, status))), new StaticSecretProvider()), new(), NullLogger<IneOcrService>.Instance), employees);
    internal static HttpResponseMessage Post(ApiHttpHarness host, string? selector = null, byte[]? bytes = null, string mime = "image/png")
    {
        using var form = new MultipartFormDataContent();
        if (selector is not null) form.Add(new StringContent(selector), "tipoDocumento");
        using var photo = OcrTimeBudgetTests.Photo();
        var file = new ByteArrayContent(bytes ?? photo.ToArray()); file.Headers.ContentType = new(mime);
        form.Add(file,"image","synthetic.png");
        using var request = new HttpRequestMessage(HttpMethod.Post,"/api/rag-turnno/ocr-ine") { Content = form };
        request.Headers.ExpectContinue = true;
        return host.Client.SendAsync(request).GetAwaiter().GetResult();
    }
    private static JsonElement Body(HttpResponseMessage response) => JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.Clone();
    private static void Selectors()
    {
        using var host = Host();
        foreach (var selector in new string?[] { null,"INE" })
        {
            using var response = Post(host,selector);
            Check(response.IsSuccessStatusCode && Body(response).GetProperty("nombre").GetString() == "PERSONA", "Legacy INE changed");
        }
        foreach (var selector in new[] { "", "UNKNOWN", "ine" })
        {
            using var response = Post(host,selector); Check(response.StatusCode == HttpStatusCode.BadRequest, "Invalid selector admitted");
        }
        using var license = Host("GOBIERNO DEL ESTADO DE GUERRERO\nLA UNION DE ISIDORO MONTES DE OCA\nLICENCIA DE CONDUCIR\nPERSONA DE PRUEBA\nEXPEDICION: 01/01/2024\nVENCIMIENTO: 01/01/2029\nDEMO-0001\nCHOFER");
        using var read = Post(license,LicenseOcrParsers.Guerrero);
        Check(read.IsSuccessStatusCode && Body(read).GetProperty("requiereRevision").GetBoolean() && Body(read).GetProperty("nombre").ValueKind == JsonValueKind.Null, "Guerrero uncertainty lost");
        using var wrong = Post(license,LicenseOcrParsers.Michoacan);
        Check(Body(wrong).GetProperty("estadoDocumento").GetString() == "NO_SOPORTADO", "Selected format mismatch admitted");
        using var blank = Host(""); using var unreadable = Post(blank);
        Check(Body(unreadable).GetProperty("estadoDocumento").GetString()=="ILEGIBLE", "Unreadable document lost its state across readings");
    }
    private static void Files()
    {
        using var host = Host();
        foreach (var bytes in new[] { Array.Empty<byte>(), Encoding.UTF8.GetBytes("not an image") })
        { using var response = Post(host,bytes:bytes); Check(response.StatusCode == HttpStatusCode.BadRequest, "Invalid content admitted"); }
        using var mime = Post(host,mime:"text/plain"); Check(mime.StatusCode == HttpStatusCode.BadRequest,"Invalid MIME admitted");
        using var absent = host.Client.PostAsync("/api/rag-turnno/ocr-ine",new MultipartFormDataContent { { new StringContent("INE"),"tipoDocumento" } }).GetAwaiter().GetResult();
        Check(absent.StatusCode == HttpStatusCode.BadRequest,"Missing file admitted");
        using var oversized = Post(host,bytes:new byte[10*1024*1024]);
        Check(oversized.StatusCode == HttpStatusCode.RequestEntityTooLarge,"Multipart overhead must exceed total limit");
    }
    private static void Errors()
    {
        foreach (var pair in new[] { (429,HttpStatusCode.TooManyRequests), (500,HttpStatusCode.InternalServerError), (504,HttpStatusCode.GatewayTimeout) })
        {
            using var host = Host(status:pair.Item1); using var response = Post(host);
            Check(response.StatusCode == pair.Item2,"Provider error changed");
            if (pair.Item1 == 429) Check(response.Headers.RetryAfter?.Delta?.TotalSeconds == 45,"Retry-After lost");
        }
    }
    private static void IncompleteRegistration()
    {
        using var host = Host("NOMBRE\nPRUEBA\nSINTETICA\nPERSONA");
        using var ocr = Post(host); Check(Body(ocr).GetProperty("requiereRevision").GetBoolean(),"Partial review lost");
        using var response = host.Client.PostAsync("/api/rag-turnno/register-employee",new StringContent("{\"nombre\":\"PERSONA\",\"primerApellido\":\"PRUEBA\"}",Encoding.UTF8,"application/json")).GetAwaiter().GetResult();
        Check(response.StatusCode == HttpStatusCode.BadRequest && Body(response).GetProperty("resultCode").GetInt32()==2,"Incomplete identity reached persistence");
    }
    private static void Swagger()
    {
        using var host = Host();
        var raw = host.Client.GetStringAsync("/swagger/RAG-TURNNO/swagger.json").GetAwaiter().GetResult();
        var body = JsonDocument.Parse(raw).RootElement;
        Check(body.GetProperty("paths").GetProperty("/api/rag-turnno/employees/{employeeId}/biometric-status").GetProperty("get").GetProperty("deprecated").GetBoolean(),"GET not deprecated");
        Check(raw.Contains("tipoDocumento") && raw.Contains("estadoCampos") && body.GetProperty("paths").GetProperty("/api/rag-turnno/employees/biometric-status").TryGetProperty("post",out _),"Swagger contract absent");
    }
    private static void Check(bool ok,string message) { if(!ok) throw new Exception(message); }
    private sealed class ReadHandler(string text,int status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if(status==504) throw new TimeoutException("Synthetic timeout");
            if(request.Method==HttpMethod.Post)
            {
                var response = new HttpResponseMessage(status==200 ? HttpStatusCode.Accepted : (HttpStatusCode)status);
                response.Headers.TryAddWithoutValidation(status==200 ? "Operation-Location" : "Retry-After", status==200 ? "https://example.test/operation" : "45");
                return Task.FromResult(response);
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { status="succeeded",analyzeResult=new { content=text } })) });
        }
    }
}
