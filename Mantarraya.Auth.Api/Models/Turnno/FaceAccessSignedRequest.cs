namespace Mantarraya.Auth.Api.Models.Turnno;

// Raw text is retained so canonical input validation precedes signature verification.
public sealed record FaceAccessSignedRequest(string AttemptId, string DeviceId, string RemainingBudgetMs, IFormFile Image);
