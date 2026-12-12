using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.IdentityModel.Tokens;

namespace Mantarraya.Auth.Api.Services
{
    public sealed class FirebasePushNotificationService
    {
        private const string FirebaseScope = "https://www.googleapis.com/auth/firebase.messaging";
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;
        private readonly SemaphoreSlim _tokenLock = new(1, 1);
        private string? _cachedAccessToken;
        private DateTimeOffset _cachedAccessTokenExpiresAt;

        public FirebasePushNotificationService(HttpClient httpClient, IConfiguration configuration)
        {
            _httpClient = httpClient;
            _configuration = configuration;
        }

        public async Task<PushDispatchResult> SendToUserDevicesAsync(
            IReadOnlyList<string> pushTokens,
            string text,
            CancellationToken cancellationToken,
            KioskNotificationPayload? kiosk = null)
        {
            if (pushTokens.Count == 0)
            {
                return new PushDispatchResult(0, 0, Array.Empty<PushDispatchItemResult>());
            }

            var serviceAccount = await LoadServiceAccountAsync(cancellationToken);
            var accessToken = await GetAccessTokenAsync(serviceAccount, cancellationToken);
            var title = _configuration["Firebase:DefaultNotificationTitle"] ?? "TPRefacciones";
            var endpoint = $"https://fcm.googleapis.com/v1/projects/{serviceAccount.ProjectId}/messages:send";

            var results = new List<PushDispatchItemResult>(pushTokens.Count);

            foreach (var pushToken in pushTokens)
            {
                var message = new Dictionary<string,object>
                {
                    ["token"] = pushToken,
                    ["notification"] = new { title = kiosk is null ? title : "TURNNO", body = text }
                };
                if(kiosk is not null) message["data"] = new Dictionary<string,string> {
                    ["eventId"]=kiosk.EventId.ToString("D"),["requestId"]=kiosk.RequestId.ToString("D"),["requestType"]=kiosk.RequestType,
                    ["reference"]="/api/turnno/kiosk-devices/preregistrations"
                };
                var requestBody = new { message };

                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(requestBody, JsonOptions),
                        Encoding.UTF8,
                        "application/json")
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

                using var response = await _httpClient.SendAsync(request, cancellationToken);
                var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    results.Add(new PushDispatchItemResult(pushToken, true, null));
                    continue;
                }

                results.Add(new PushDispatchItemResult(
                    pushToken,
                    false,
                    string.IsNullOrWhiteSpace(responseBody) ? response.ReasonPhrase : responseBody));
            }

            return new PushDispatchResult(
                results.Count(x => x.Success),
                results.Count(x => !x.Success),
                results);
        }

        private async Task<FirebaseServiceAccount> LoadServiceAccountAsync(CancellationToken cancellationToken)
        {
            var configuredJson =
                _configuration["Firebase:ServiceAccountJson"] ??
                Environment.GetEnvironmentVariable("FIREBASE_SERVICE_ACCOUNT_JSON");

            if (!string.IsNullOrWhiteSpace(configuredJson))
            {
                return DeserializeServiceAccount(configuredJson, "Firebase service account JSON");
            }

            var configuredPath =
                _configuration["Firebase:ServiceAccountPath"] ??
                Environment.GetEnvironmentVariable("FIREBASE_SERVICE_ACCOUNT_PATH");

            if (string.IsNullOrWhiteSpace(configuredPath))
            {
                var fallbackPaths = new[]
                {
                    Path.Combine(AppContext.BaseDirectory, "firebase-service-account.json"),
                    Path.Combine(Directory.GetCurrentDirectory(), "firebase-service-account.json")
                };

                configuredPath = fallbackPaths.FirstOrDefault(File.Exists);
            }

            if (string.IsNullOrWhiteSpace(configuredPath) || !File.Exists(configuredPath))
            {
                throw new InvalidOperationException(
                    "Firebase service account was not found. Configure Firebase:ServiceAccountJson, FIREBASE_SERVICE_ACCOUNT_JSON, Firebase:ServiceAccountPath, or FIREBASE_SERVICE_ACCOUNT_PATH.");
            }

            var json = await File.ReadAllTextAsync(configuredPath, cancellationToken);
            return DeserializeServiceAccount(json, "Firebase service account file");
        }

        private static FirebaseServiceAccount DeserializeServiceAccount(string json, string sourceName)
        {
            var serviceAccount = JsonSerializer.Deserialize<FirebaseServiceAccount>(json, JsonOptions);
            if (serviceAccount == null ||
                string.IsNullOrWhiteSpace(serviceAccount.ProjectId) ||
                string.IsNullOrWhiteSpace(serviceAccount.PrivateKey) ||
                string.IsNullOrWhiteSpace(serviceAccount.ClientEmail) ||
                string.IsNullOrWhiteSpace(serviceAccount.TokenUri))
            {
                throw new InvalidOperationException($"{sourceName} is invalid or incomplete.");
            }

            return serviceAccount;
        }

        private async Task<string> GetAccessTokenAsync(FirebaseServiceAccount serviceAccount, CancellationToken cancellationToken)
        {
            await _tokenLock.WaitAsync(cancellationToken);
            try
            {
                if (!string.IsNullOrWhiteSpace(_cachedAccessToken) &&
                    _cachedAccessTokenExpiresAt > DateTimeOffset.UtcNow.AddMinutes(1))
                {
                    return _cachedAccessToken;
                }

                var jwt = CreateSignedJwt(serviceAccount);
                using var request = new HttpRequestMessage(HttpMethod.Post, serviceAccount.TokenUri)
                {
                    Content = new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                        ["assertion"] = jwt
                    })
                };

                using var response = await _httpClient.SendAsync(request, cancellationToken);
                var body = await response.Content.ReadAsStringAsync(cancellationToken);

                if (!response.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException($"Firebase access token request failed: {body}");
                }

                var tokenResponse = JsonSerializer.Deserialize<GoogleAccessTokenResponse>(body, JsonOptions)
                    ?? throw new InvalidOperationException("Firebase access token response was empty.");

                _cachedAccessToken = tokenResponse.AccessToken;
                _cachedAccessTokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(tokenResponse.ExpiresIn);

                return _cachedAccessToken;
            }
            finally
            {
                _tokenLock.Release();
            }
        }

        private static string CreateSignedJwt(FirebaseServiceAccount serviceAccount)
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(serviceAccount.PrivateKey);

            var rsaKey = new RsaSecurityKey(rsa.ExportParameters(true))
            {
                CryptoProviderFactory = new CryptoProviderFactory
                {
                    CacheSignatureProviders = false
                }
            };

            var credentials = new SigningCredentials(
                rsaKey,
                SecurityAlgorithms.RsaSha256);

            var now = DateTimeOffset.UtcNow;
            var claims = new List<Claim>
            {
                new("scope", FirebaseScope),
                new(JwtRegisteredClaimNames.Iat, EpochTime.GetIntDate(now.UtcDateTime).ToString(), ClaimValueTypes.Integer64)
            };

            var token = new JwtSecurityToken(
                issuer: serviceAccount.ClientEmail,
                audience: serviceAccount.TokenUri,
                claims: claims,
                notBefore: now.UtcDateTime,
                expires: now.AddHours(1).UtcDateTime,
                signingCredentials: credentials);

            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        public sealed record PushDispatchResult(
            int SuccessCount,
            int FailureCount,
            IReadOnlyList<PushDispatchItemResult> Results);

        public sealed record KioskNotificationPayload(Guid EventId,Guid RequestId,string RequestType);

        public sealed record PushDispatchItemResult(
            string PushToken,
            bool Success,
            string? Error);

        private sealed class GoogleAccessTokenResponse
        {
            [JsonPropertyName("access_token")]
            public string AccessToken { get; set; } = string.Empty;

            [JsonPropertyName("expires_in")]
            public int ExpiresIn { get; set; }

            [JsonPropertyName("token_type")]
            public string TokenType { get; set; } = string.Empty;
        }

        private sealed class FirebaseServiceAccount
        {
            [JsonPropertyName("project_id")]
            public string ProjectId { get; set; } = string.Empty;

            [JsonPropertyName("private_key")]
            public string PrivateKey { get; set; } = string.Empty;

            [JsonPropertyName("client_email")]
            public string ClientEmail { get; set; } = string.Empty;

            [JsonPropertyName("token_uri")]
            public string TokenUri { get; set; } = string.Empty;
        }
    }
}
