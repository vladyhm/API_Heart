using Microsoft.AspNetCore.Authorization;

namespace Mantarraya.Auth.Api.Services;

public static class RagTurnnoAccessPolicy
{
    public const string Name = "RagTurnno";
    public static void Configure(AuthorizationOptions options) => options.AddPolicy(Name, policy =>
        policy.RequireAuthenticatedUser().RequireAssertion(context => Allows(context.User)));

    public static bool Allows(System.Security.Claims.ClaimsPrincipal user)
    {
        var ids = user.FindAll("applicationId").ToArray();
        var codes = user.FindAll("applicationCode").ToArray();
        return user.Identities.Any(identity => identity.IsAuthenticated) && !user.IsInRole("GUEST") && ids.Length == 1 && codes.Length == 1 &&
            Guid.TryParse(ids[0].Value, out var id) && id == Guid.Parse("9CEDF724-D6FE-F011-832E-0022487BBE5D") &&
            codes[0].Value == "TURNNO";
    }
}
