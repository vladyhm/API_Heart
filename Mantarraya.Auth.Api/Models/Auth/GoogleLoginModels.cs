using System.ComponentModel.DataAnnotations;

namespace Mantarraya.Auth.Api.Models.Auth;

public sealed record GoogleLoginChallengeRequest(
    [param: Required, StringLength(64)] string? ApplicationCode);

public sealed record GoogleLoginChallengeResponse(string Nonce, DateTime ExpiresAt);

public sealed record GoogleLoginRequest(
    [param: Required, StringLength(16384)] string? Credential,
    [param: Required, StringLength(64)] string? ApplicationCode,
    [param: StringLength(512)] string? InvitationCode);

public sealed record GoogleVerifiedIdentity(string Subject, string Nonce);
