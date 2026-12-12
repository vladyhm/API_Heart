using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace Mantarraya.Auth.Api.Services;

public static class RagAlphaInventoryAccessPolicy
{
    public const string Name = "RagAlphaInventory";

    public static void Configure(AuthorizationOptions options) => options.AddPolicy(Name, policy =>
        policy.RequireAuthenticatedUser().RequireAssertion(context => Allows(context.User)));

    public static bool Allows(ClaimsPrincipal user)
    {
        var ids = user.FindAll("applicationId").ToArray();
        var codes = user.FindAll("applicationCode").ToArray();

        return user.Identities.Any(identity => identity.IsAuthenticated)
            && !user.IsInRole("GUEST")
            && ids.Length == 1
            && Guid.TryParse(ids[0].Value, out _)
            && codes.Length == 1
            && string.Equals(codes[0].Value, "HINEBA", StringComparison.Ordinal);
    }
}
