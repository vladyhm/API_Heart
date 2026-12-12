using Mantarraya.Auth.Api.Controllers;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Mvc;

internal static class AuthReadGateTests
{
    public static IEnumerable<(string Name, Action Test)> All => new[] { ("Login overlaps independent reads but gates all writes on catalog and membership", (Action)Run) };
    internal static void Run()
    {
        var repo = new Reads();
        var controller = new AuthController(repo, new PasswordHasher(), null!, null!, null!, MultiApplicationAuthTests.Config, null!);
        var pending = controller.Login(new("synthetic", "synthetic-test-password", "TURNNO"));
        try
        {
            EmployeePhoneTests.Check(repo.MembershipReads == 1, "Independent membership read must start while catalog is pending");
            EmployeePhoneTests.Check(!pending.IsCompleted && repo.Writes == 0, "No response/token/write before both validations");
        }
        finally { repo.Catalog.TrySetResult(null); }
        EmployeePhoneTests.Check(pending.GetAwaiter().GetResult() is UnauthorizedObjectResult && repo.Writes == 0, "Disabled/unknown catalog must reject with zero writes");
    }
    private sealed class Reads() : AuthRepository(MultiApplicationAuthTests.Config)
    {
        public readonly TaskCompletionSource<string?> Catalog = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int MembershipReads, Writes;
        public override Task<Guid?> ResolveApplicationIdAsync(string code) => Task.FromResult<Guid?>(Guid.Parse("9CEDF724-D6FE-F011-832E-0022487BBE5D"));
        public override Task<string?> GetApplicationCodeAsync(Guid id) => Catalog.Task;
        public override Task<(UserWithRoleRow? user, List<string> roles)> GetUserWithRolesAsync(string name, Guid? applicationId = null)
        { MembershipReads++; return Task.FromResult<(UserWithRoleRow?, List<string>)>((null, new())); }
        public override Task LogLoginAsync(Guid id) { Writes++; return Task.CompletedTask; }
        public override Task SaveRefreshTokenAsync(Guid userId, byte[] hash, DateTime expiresAt, Guid? applicationId = null) { Writes++; return Task.CompletedTask; }
    }
}
