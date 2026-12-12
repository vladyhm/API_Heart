using System.Security.Claims;
using Mantarraya.Auth.Api.Services;

internal static class RagMarVirtualAuthorizationTests
{
    private const string FaroApplicationId = "B412433E-F36B-1410-89C1-007ABD9C3A9B";

    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("SPEC004 RAG-MarVirtual allows Faro admin only", AllowsFaroAdmin),
        ("SPEC004 RAG-MarVirtual denies non-Faro and non-admin identities", DeniesOtherIdentities)
    ];

    private static void AllowsFaroAdmin()
    {
        var user = CreatePrincipal(true, FaroApplicationId, "ELFARO", "FARO_ADMIN");
        if (!RagMarVirtualAccessPolicy.Allows(user))
            throw new Exception("An authenticated ELFARO FARO_ADMIN identity was denied.");
    }

    private static void DeniesOtherIdentities()
    {
        var cases = new[]
        {
            CreatePrincipal(false, FaroApplicationId, "ELFARO", "FARO_ADMIN"),
            CreatePrincipal(true, Guid.NewGuid().ToString(), "OTHER", "FARO_ADMIN"),
            CreatePrincipal(true, FaroApplicationId, "ELFARO", "OPERATOR"),
            CreatePrincipal(true, FaroApplicationId, "ELFARO", "FARO_ADMIN", "GUEST"),
            CreatePrincipal(true, FaroApplicationId, "ELFARO", "FARO_ADMIN", duplicateApplicationId: true)
        };

        if (cases.Any(RagMarVirtualAccessPolicy.Allows))
            throw new Exception("A non-admin, guest, other-app, unauthenticated, or ambiguous identity was allowed.");
    }

    private static ClaimsPrincipal CreatePrincipal(
        bool authenticated, string applicationId, string applicationCode, string role, string? additionalRole = null,
        bool duplicateApplicationId = false)
    {
        var claims = new List<Claim>
        {
            new("applicationId", applicationId),
            new("applicationCode", applicationCode),
            new(ClaimTypes.Role, role)
        };
        if (duplicateApplicationId)
            claims.Add(new("applicationId", applicationId));
        if (additionalRole is not null)
            claims.Add(new(ClaimTypes.Role, additionalRole));

        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticated ? "Bearer" : null));
    }
}
