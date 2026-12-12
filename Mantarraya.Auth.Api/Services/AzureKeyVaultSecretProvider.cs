using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using System.Collections.Concurrent;

namespace Mantarraya.Auth.Api.Services
{
    public sealed class AzureKeyVaultSecretProvider : ISecretProvider
    {
        private const string DefaultVaultName = "kv-mantarraya";

        private readonly SecretClient _secretClient;
        private readonly ConcurrentDictionary<string, string> _cache = new(StringComparer.OrdinalIgnoreCase);

        public AzureKeyVaultSecretProvider(IConfiguration configuration)
        {
            var vaultUri = configuration["KeyVault:VaultUri"];
            if (string.IsNullOrWhiteSpace(vaultUri))
            {
                var vaultName = configuration["KeyVault:VaultName"];
                if (string.IsNullOrWhiteSpace(vaultName))
                {
                    vaultName = DefaultVaultName;
                }

                vaultUri = $"https://{vaultName}.vault.azure.net/";
            }

            _secretClient = new SecretClient(new Uri(vaultUri), new DefaultAzureCredential());
        }

        public async Task<string> GetSecretAsync(string secretName, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(secretName))
            {
                throw new ArgumentException("Secret name is required.", nameof(secretName));
            }

            if (_cache.TryGetValue(secretName, out var cachedValue))
            {
                FaceDetectionTiming.CacheRead(hit: true);
                return cachedValue;
            }

            FaceDetectionTiming.CacheRead(hit: false);
            var response = await _secretClient.GetSecretAsync(secretName, cancellationToken: cancellationToken);
            var value = response.Value.Value;

            if (string.IsNullOrWhiteSpace(value))
            {
                throw new InvalidOperationException($"Key Vault secret '{secretName}' is missing or empty.");
            }

            _cache[secretName] = value;
            return value;
        }
    }
}
