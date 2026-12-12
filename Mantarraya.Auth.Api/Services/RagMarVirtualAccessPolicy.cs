using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace Mantarraya.Auth.Api.Services;

public static class RagMarVirtualAccessPolicy
{
    public const string Name = "RagMarVirtualAdmin";

    public static void Configure(AuthorizationOptions options) => options.AddPolicy(Name, policy =>
        policy.RequireAuthenticatedUser().RequireAssertion(context => Allows(context.User)));

    public static bool Allows(ClaimsPrincipal user)
    {
        var ids = user.FindAll("applicationId").ToArray();
        var codes = user.FindAll("applicationCode").ToArray();
        return user.Identities.Any(identity => identity.IsAuthenticated)
            && !user.IsInRole("GUEST")
            && ids.Length == 1
            && Guid.TryParse(ids[0].Value, out var applicationId)
            && applicationId == Guid.Parse("B412433E-F36B-1410-89C1-007ABD9C3A9B")
            && codes.Length == 1
            && string.Equals(codes[0].Value, "ELFARO", StringComparison.Ordinal)
            && user.IsInRole("FARO_ADMIN");
    }
}
