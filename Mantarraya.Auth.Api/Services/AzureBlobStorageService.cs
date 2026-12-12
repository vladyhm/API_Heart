using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Azure;

namespace Mantarraya.Auth.Api.Services
{
    public sealed class AzureBlobStorageService
    {
        private const string DefaultContainerName = "tprefacciones-images";
        private readonly Lazy<BlobServiceClient> _serviceClient;
        private readonly string _containerName;
        private readonly InventoryContainerValidationGate _inventoryValidation = new();
        private readonly ILogger _logger;

        public sealed record InventoryBlobUpload(Uri Uri, ETag ETag);

        public AzureBlobStorageService(IConfiguration configuration, ILogger<AzureBlobStorageService>? logger = null)
        {
            _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<AzureBlobStorageService>.Instance;
            var connectionString = configuration["AzureBlob:ConnectionString"];
            _serviceClient = new Lazy<BlobServiceClient>(() =>
            {
                if (string.IsNullOrWhiteSpace(connectionString))
                    throw new InvalidOperationException("Missing AzureBlob:ConnectionString configuration.");
                return new BlobServiceClient(connectionString);
            }, LazyThreadSafetyMode.ExecutionAndPublication);
            _containerName = configuration["AzureBlob:Container"] ?? DefaultContainerName;
        }

        public async Task<string> UploadAsync(
            Stream content,
            string blobName,
            string contentType,
            CancellationToken cancellationToken)
        {
            var container = _serviceClient.Value.GetBlobContainerClient(_containerName);
            await container.CreateIfNotExistsAsync(
                publicAccessType: PublicAccessType.None,
                cancellationToken: cancellationToken);

            var blob = container.GetBlobClient(blobName);
            await blob.UploadAsync(
                content,
                new BlobHttpHeaders { ContentType = contentType },
                cancellationToken: cancellationToken);

            return blob.Uri.ToString();
        }

        // El servicio es scoped: cachear solamente la validacion exitosa dentro de esta solicitud.
        public Task ValidateInventoryContainerAsync(CancellationToken cancellationToken) =>
            _inventoryValidation.EnsureAsync(ValidateInventoryContainerCoreAsync, cancellationToken);

        private async Task ValidateInventoryContainerCoreAsync(CancellationToken cancellationToken)
        {
            using var timing = InventoryTiming.Measure(_logger, "photo.container-check");
            if (!string.Equals(_containerName, DefaultContainerName, StringComparison.Ordinal))
                throw new InvalidOperationException("Inventory Blob container does not match the approved target.");
            var accountName = _serviceClient.Value.Uri.Host.Split('.', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (!string.Equals(accountName, "tprefacciones", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Inventory Blob account does not match the approved target.");

            var container = _serviceClient.Value.GetBlobContainerClient(_containerName);
            var properties = await container.GetPropertiesAsync(cancellationToken: cancellationToken);
            if (properties.Value.PublicAccess != PublicAccessType.Blob)
                throw new InvalidOperationException("Inventory Blob container is not configured for public blob reads as approved.");
        }

        public Uri GetInventoryBlobUri(string blobName)
        {
            ValidateBlobName(blobName);
            return _serviceClient.Value.GetBlobContainerClient(DefaultContainerName).GetBlobClient(blobName).Uri;
        }

        public async Task<InventoryBlobUpload> UploadInventoryBlobIfAbsentAsync(
            Stream content, string blobName, CancellationToken cancellationToken)
        {
            ValidateBlobName(blobName);
            await ValidateInventoryContainerAsync(cancellationToken);
            var blob = _serviceClient.Value.GetBlobContainerClient(DefaultContainerName).GetBlobClient(blobName);
            var result = await blob.UploadAsync(content, new BlobUploadOptions
            {
                HttpHeaders = new BlobHttpHeaders { ContentType = "image/jpeg", CacheControl = "public, max-age=31536000, immutable" },
                Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All }
            }, cancellationToken);
            return new InventoryBlobUpload(blob.Uri, result.Value.ETag);
        }

        public async Task<byte[]?> DownloadInventoryBlobAsync(string blobUrl, CancellationToken cancellationToken)
        {
            var blob = GetInventoryBlobClient(blobUrl);
            if (blob is null) throw new InvalidOperationException("Inventory blob reference is missing.");
            await ValidateInventoryContainerAsync(cancellationToken);
            var properties = await blob.GetPropertiesAsync(cancellationToken: cancellationToken);
            if (properties.Value.ContentLength is <= 0 or > 1_048_576)
                throw new InvalidOperationException("Inventory image exceeds the approved size limit.");
            var response = await blob.DownloadContentAsync(cancellationToken);
            return response.Value.Content.ToArray();
        }

        public async Task<bool> DeleteInventoryBlobIfMatchAsync(
            string blobUrl, ETag expectedETag, CancellationToken cancellationToken)
        {
            var blob = GetInventoryBlobClient(blobUrl);
            if (blob is null) throw new InvalidOperationException("Inventory blob reference is missing.");
            await ValidateInventoryContainerAsync(cancellationToken);
            var response = await blob.DeleteIfExistsAsync(
                DeleteSnapshotsOption.IncludeSnapshots,
                new BlobRequestConditions { IfMatch = expectedETag },
                cancellationToken);
            return response.Value;
        }

        public async Task<ETag?> GetInventoryBlobETagAsync(string blobUrl, CancellationToken cancellationToken)
        {
            var blob = GetInventoryBlobClient(blobUrl);
            if (blob is null) throw new InvalidOperationException("Inventory blob reference is missing.");
            await ValidateInventoryContainerAsync(cancellationToken);
            try
            {
                var properties = await blob.GetPropertiesAsync(cancellationToken: cancellationToken);
                return properties.Value.ETag;
            }
            catch (RequestFailedException exception) when (exception.Status == 404)
            {
                return null;
            }
        }

        private BlobClient? GetInventoryBlobClient(string blobUrl)
        {
            if (!Uri.TryCreate(blobUrl, UriKind.Absolute, out var uri))
                throw new InvalidOperationException("Inventory blob reference is not an absolute URL.");
            var expected = _serviceClient.Value.GetBlobContainerClient(DefaultContainerName);
            if (!uri.Host.Equals(expected.Uri.Host, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Inventory blob reference points to an unapproved account.");
            var prefix = expected.Uri.AbsolutePath.TrimEnd('/') + "/";
            if (!uri.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal))
                throw new InvalidOperationException("Inventory blob reference points to an unapproved container.");
            var name = Uri.UnescapeDataString(uri.AbsolutePath[prefix.Length..]);
            if (string.IsNullOrWhiteSpace(name)) return null;
            ValidateBlobName(name);
            return expected.GetBlobClient(name);
        }

        private static void ValidateBlobName(string blobName)
        {
            if (string.IsNullOrWhiteSpace(blobName) || blobName.Length > 300
                || blobName.Contains("..", StringComparison.Ordinal)
                || blobName.StartsWith("/", StringComparison.Ordinal)
                || blobName.Contains('\\'))
                throw new ArgumentException("Inventory blob name is invalid.", nameof(blobName));
        }

        public async Task DeleteByUrlAsync(string blobUrl, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(blobUrl))
            {
                return;
            }

            var container = _serviceClient.Value.GetBlobContainerClient(_containerName);
            if (!Uri.TryCreate(blobUrl, UriKind.Absolute, out var blobUri))
            {
                return;
            }

            var blobPathPrefix = $"/{container.Name}/";
            var absolutePath = blobUri.AbsolutePath;
            if (!absolutePath.StartsWith(blobPathPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var blobName = Uri.UnescapeDataString(absolutePath[blobPathPrefix.Length..]);
            if (string.IsNullOrWhiteSpace(blobName))
            {
                return;
            }

            BlobBaseClient blob = container.GetBlobClient(blobName);
            await blob.DeleteIfExistsAsync(cancellationToken: cancellationToken);
        }
    }
}
