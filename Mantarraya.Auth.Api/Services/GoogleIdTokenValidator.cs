using System.IdentityModel.Tokens.Jwt;
using System.Net.Http;
using System.Security.Claims;
using Mantarraya.Auth.Api.Models.Auth;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Extensions.DependencyInjection;

namespace Mantarraya.Auth.Api.Services;

public interface IGoogleIdTokenValidator
{
    Task<GoogleVerifiedIdentity?> ValidateAsync(string idToken, CancellationToken cancellationToken);
    Task<GoogleVerifiedIdentity?> ValidateRuttoAsync(string idToken, CancellationToken cancellationToken) =>
        Task.FromResult<GoogleVerifiedIdentity?>(null);
}

public sealed class GoogleIdTokenValidator : IGoogleIdTokenValidator
{
    private const string MetadataAddress = "https://accounts.google.com/.well-known/openid-configuration";
    private static readonly string[] AllowedIssuers = ["accounts.google.com", "https://accounts.google.com"];
    private readonly IConfiguration _configuration;
    private readonly IConfigurationManager<OpenIdConnectConfiguration> _metadataManager;

    [ActivatorUtilitiesConstructor]
    public GoogleIdTokenValidator(HttpClient httpClient, IConfiguration configuration)
        : this(configuration, new ConfigurationManager<OpenIdConnectConfiguration>(
            MetadataAddress,
            new OpenIdConnectConfigurationRetriever(),
            new HttpDocumentRetriever(httpClient) { RequireHttps = true }))
    {
    }

    public GoogleIdTokenValidator(
        IConfiguration configuration,
        IConfigurationManager<OpenIdConnectConfiguration> metadataManager)
    {
        _configuration = configuration;
        _metadataManager = metadataManager;
    }

    public Task<GoogleVerifiedIdentity?> ValidateAsync(string idToken, CancellationToken cancellationToken) =>
        ValidateConfiguredAsync(idToken, _configuration["Auth:Google:ClientId"], cancellationToken);

    public Task<GoogleVerifiedIdentity?> ValidateRuttoAsync(string idToken, CancellationToken cancellationToken) =>
        ValidateConfiguredAsync(idToken, _configuration["Auth:RUTTO:Google:ClientId"], cancellationToken);

    private async Task<GoogleVerifiedIdentity?> ValidateConfiguredAsync(
        string idToken, string? clientId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(idToken))
        {
            return null;
        }

        var metadata = await _metadataManager.GetConfigurationAsync(cancellationToken);
        try
        {
            return ValidateAgainstMetadata(idToken, clientId, metadata);
        }
        catch (SecurityTokenSignatureKeyNotFoundException)
        {
            _metadataManager.RequestRefresh();
            var refreshedMetadata = await _metadataManager.GetConfigurationAsync(cancellationToken);
            try
            {
                return ValidateAgainstMetadata(idToken, clientId, refreshedMetadata);
            }
            catch (SecurityTokenException)
            {
                return null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
        catch (SecurityTokenException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static GoogleVerifiedIdentity? ValidateAgainstMetadata(
        string idToken,
        string clientId,
        OpenIdConnectConfiguration metadata)
    {
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var principal = handler.ValidateToken(idToken, new TokenValidationParameters
        {
            RequireSignedTokens = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = metadata.SigningKeys,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ValidateIssuer = true,
            ValidIssuers = AllowedIssuers,
            ValidateAudience = true,
            ValidAudience = clientId,
            RequireAudience = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        }, out var validatedToken);

        if (validatedToken is not JwtSecurityToken jwt ||
            jwt.Header.Alg != SecurityAlgorithms.RsaSha256 ||
            !AllowedIssuers.Contains(jwt.Issuer, StringComparer.Ordinal) ||
            jwt.Audiences.Count() != 1 ||
            !string.Equals(jwt.Audiences.Single(), clientId, StringComparison.Ordinal))
        {
            return null;
        }

        var subject = principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
        var nonce = principal.FindFirst("nonce")?.Value;
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > 255 ||
            string.IsNullOrWhiteSpace(nonce) || nonce.Length > 512)
        {
            return null;
        }

        return new GoogleVerifiedIdentity(subject, nonce);
    }
}
