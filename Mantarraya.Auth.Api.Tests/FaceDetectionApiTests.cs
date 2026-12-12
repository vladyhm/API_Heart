using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;

internal static class FaceDetectionApiTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("Face detection API keeps the approved route and multipart field", EndpointContract),
        ("Face detection API rejects missing and oversized images before external calls", RejectsInvalidImages),
        ("Face detection API does not require Idempotency-Key", NoIdempotencyHeader)
    ];

    private static void EndpointContract()
    {
        var source = File.ReadAllText(Path.Combine(ProjectRoot(), "Mantarraya.Auth.Api", "Controllers", "Rag", "RagTurnnoController.cs"));
        Check(source.Contains("[HttpPost(\"face-detection/identify\")]") && source.Contains("[FromForm(Name = \"image\")]") &&
            typeof(RagTurnnoController).GetCustomAttributes<AuthorizeAttribute>().Any(attribute => attribute.Policy == RagTurnnoAccessPolicy.Name),
            "Route, multipart field or TURNNO application authorization changed.");
        Check(source.Contains("StatusCodes.Status413PayloadTooLarge") && source.Contains("RetryAfter"), "Required error mapping is missing.");
    }

    private static void RejectsInvalidImages()
    {
        var controller = CreateController();
        var missing = controller.IdentifyFace(new RagTurnnoController.FaceDetectionFormRequest(), CancellationToken.None).GetAwaiter().GetResult() as ObjectResult;
        Check(missing?.StatusCode == StatusCodes.Status400BadRequest, "Missing image must return 400.");

        var bytes = new byte[(10 * 1024 * 1024) + 1];
        var file = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "image", "image.jpeg") { Headers = new HeaderDictionary(), ContentType = "image/jpeg" };
        var tooLarge = controller.IdentifyFace(new RagTurnnoController.FaceDetectionFormRequest { Image = file }, CancellationToken.None).GetAwaiter().GetResult() as ObjectResult;
        Check(tooLarge?.StatusCode == StatusCodes.Status413PayloadTooLarge, "Oversized image must return 413.");
    }

    private static void NoIdempotencyHeader()
    {
        var contract = File.ReadAllText(Path.Combine(TurnnoRoot(), "specs", "006-continuous-face-identification-inout", "contracts", "face-detection.md"));
        Check(contract.Contains("No se requiere idempotencia persistente") && !contract.Contains("Idempotency-Key:"), "Current contract must not require Idempotency-Key.");
    }

    private static RagTurnnoController CreateController()
    {
        var ocr = new IneOcrService(new DocumentIntelligenceService(new EmptyFactory(), new EmptySecrets()), new IneOcrParser(), NullLogger<IneOcrService>.Instance);
        return new RagTurnnoController(ocr, new TurnnoEmployeesRepository(new EmptySecrets()), NullLogger<RagTurnnoController>.Instance)
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
    }
    private static string ProjectRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && directory.Name != "Mantarraya.Auth.Api.Tests") directory = directory.Parent;
        return directory?.Parent?.FullName ?? throw new Exception("Project root not found.");
    }
    private static string TurnnoRoot() => Path.GetFullPath(Path.Combine(ProjectRoot(), "..", "Turnno"));
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private sealed class EmptySecrets : ISecretProvider { public Task<string> GetSecretAsync(string name, CancellationToken cancellationToken = default) => Task.FromResult(string.Empty); }
    private sealed class EmptyFactory : IHttpClientFactory { public HttpClient CreateClient(string name) => new(new HttpClientHandler()); }
}
