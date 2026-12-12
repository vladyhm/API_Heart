using System.Reflection;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Models.Turnno;
using Microsoft.AspNetCore.Mvc;

internal static class FaceAccessLivenessContractTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("Liveness contract exposes only the three signed POST routes", ExposesOnlySignedRoutes),
        ("Liveness completion contract excludes client-controlled attendance evidence", CompletionDoesNotTrustClientEvidence),
        ("Swagger declares Bearer JWT explicitly for all Liveness routes", SwaggerDeclaresBearerForLiveness)
    ];

    private static void ExposesOnlySignedRoutes()
    {
        var actions = typeof(RagTurnnoController).GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Where(method => method.Name is "CreateLivenessSession" or "CompleteLiveness" or "CancelLiveness")
            .Select(method => method.GetCustomAttribute<HttpPostAttribute>()?.Template)
            .OrderBy(template => template)
            .ToArray();
        Check(actions.SequenceEqual(new[]
        {
            "face-detection/liveness-cancel",
            "face-detection/liveness-complete",
            "face-detection/liveness-session"
        }), "The liveness route set changed.");
    }

    private static void CompletionDoesNotTrustClientEvidence()
    {
        var supplied = typeof(LivenessCompleteRequest).GetProperties().Select(property => property.Name).ToHashSet(StringComparer.Ordinal);
        Check(supplied.SetEquals(new[] { "AttemptId", "DeviceId", "SessionId", "Digest" }), "Completion accepts client-controlled attendance or liveness evidence.");
        Check(!typeof(LivenessSessionResponse).GetProperties().Any(property => property.Name.Contains("Image", StringComparison.OrdinalIgnoreCase)), "Session response exposes image data.");
    }

    private static void SwaggerDeclaresBearerForLiveness()
    {
        var source = File.ReadAllText(Path.Combine(ProjectRoot(), "Mantarraya.Auth.Api", "Program.cs"));
        Check(source.Contains("AddSecurityDefinition(\"Bearer\"", StringComparison.Ordinal), "Swagger does not declare Bearer.");
        Check(source.Contains("OperationFilter<LivenessBearerSecurityOperationFilter>()", StringComparison.Ordinal), "Swagger does not register the Liveness security filter.");
        foreach (var action in new[] { "CreateLivenessSession", "CompleteLiveness", "CancelLiveness" })
        {
            Check(source.Contains($"\"{action}\"", StringComparison.Ordinal), $"Swagger does not protect {action} explicitly.");
        }
    }

    private static string ProjectRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && directory.Name != "Mantarraya.Auth.Api.Tests")
        {
            directory = directory.Parent;
        }

        return directory?.Parent?.FullName
            ?? throw new InvalidOperationException("Project root not found.");
    }

    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
}
