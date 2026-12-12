# Restore point: 2026-08-30 (before GUEST changes)

This is the restore point requested on 2026-08-31. It represents the state
immediately before the GUEST login and price-redaction changes made today.

## Scope to revert

Remove `DataBase/security.GuestUser.Seed.sql` and reverse only these changes:

1. `Mantarraya.Auth.Api/appsettings.json`
   - Remove `Auth:GuestUserName`.

2. `Mantarraya.Auth.Api/Program.cs`
   - Replace the configured `DefaultPolicy` and `PartSearch` policy block with:

   ```csharp
   builder.Services.AddAuthorization();
   ```

3. `Mantarraya.Auth.Api/Data/AuthRepository.cs`
   - Remove `GetApplicationCodeAsync`.

4. `Mantarraya.Auth.Api/Controllers/AuthController.cs`
   - Restore this request model:

   ```csharp
   public record LoginRequest(string UserName, string Password, string ApplicationCode);
   ```

   - Restore login validation to require `ApplicationCode`, resolve it through
     `ResolveApplicationIdAsync(request.ApplicationCode)`, look up
     `request.UserName`, and always call `VerifyPassword(request.Password, ...)`.
   - Remove the guest-only application resolution, `GuestUserName` lookup,
     `GUEST` role check, and the `applicationCode` field added to the response.

5. `Mantarraya.Auth.Api/Controllers/Rag/RagSearchController.cs`
   - Change both `PartSearch` attributes back to `[Authorize]`.
   - Remove the `Mantarraya.Auth.Api.Models` using added for this feature.
   - Return `items` directly in both responses and remove
     `GetItemsForCurrentUser`.

6. `Mantarraya.Auth.Api/Controllers/Rag/RagDataController.cs`
   - Change `[Authorize(Policy = "PartSearch")]` back to `[Authorize]` for
     `recommended-parts` and `part`.
   - Restore `items = NormalizeRecommendedParts(items)` in recommendations.
   - Restore `NormalizeRecommendedParts(IReadOnlyList<dynamic> items)` without
     `hidePrices` or `IsPriceField`; copy every key into its response entry.

## Expected restored behavior

- `/api/Auth/login` again requires `userName`, `password`, and
  `applicationCode`.
- There is no GUEST role/login flow or technical guest account seed.
- Search and recommendations return their original price/discount fields.
- Authorization uses the original default configuration.

## Validation after restoration

Run:

```powershell
dotnet build Mantarraya.Auth.Api\Mantarraya.Auth.Api.csproj --no-restore
```

This workspace has an empty `.git` directory, so this restore point is a
reconstructed, scoped rollback manifest rather than a Git commit or tag.
