using System.Security.Cryptography;
using Azure;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.HinebaCatalog;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Processing;

namespace Mantarraya.Auth.Api.Services;

public sealed record HinebaInventoryMobileResult(
    CatalogInventoryMobileResponse Response,
    byte[]? PhotoBytes = null,
    bool NoPhoto = false);

public interface IHinebaInventoryMobileService
{
    Task<HinebaInventoryMobileResult> ExecuteAsync(
        Guid userId,
        Guid applicationId,
        CatalogInventoryMobileRequest request,
        CancellationToken cancellationToken);
}

public sealed class HinebaInventoryMobileService(
    IHinebaCatalogRepository repository,
    AzureBlobStorageService blobStorage,
    ILogger<HinebaInventoryMobileService>? logger = null) : IHinebaInventoryMobileService
{
    private readonly ILogger _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<HinebaInventoryMobileService>.Instance;
    private const int MaxPhotoBytes = 1_048_576;

    public async Task<HinebaInventoryMobileResult> ExecuteAsync(
        Guid userId,
        Guid applicationId,
        CatalogInventoryMobileRequest request,
        CancellationToken cancellationToken)
    {
        var validation = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
        if (!System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
                request, new System.ComponentModel.DataAnnotations.ValidationContext(request), validation, validateAllProperties: true))
            throw new HinebaCatalogOperationException("INVALID_REQUEST", "Los datos de la solicitud no son válidos.", 400);

        if (request.Action == "photo")
        {
            var row = await ExecuteSqlAsync(userId, applicationId, new CatalogInventoryMobileSqlRequest
            {
                MobileAction = "photo",
                ProductId = request.ProductId
            }, cancellationToken);
            if (row is null) throw new HinebaCatalogOperationException("FORBIDDEN", "No tiene permiso para esta operación.", 403);
            if (row.Outcome == "NO_PHOTO")
                return new HinebaInventoryMobileResult(ToResponse(row), NoPhoto: true);
            if (string.IsNullOrWhiteSpace(row.LargeImagePath))
                throw new HinebaCatalogUnavailableException();
            byte[]? image;
            try { image = await blobStorage.DownloadInventoryBlobAsync(row.LargeImagePath, cancellationToken); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception exception) when (exception is RequestFailedException or InvalidOperationException or ArgumentException or IOException)
            { throw new HinebaCatalogUnavailableException(); }
            if (image is null || image.Length is 0 or > MaxPhotoBytes)
                throw new HinebaCatalogUnavailableException();
            return new HinebaInventoryMobileResult(ToResponse(row), image);
        }

        if (request.Action == "status")
        {
            var row = await ExecuteSqlAsync(userId, applicationId, new CatalogInventoryMobileSqlRequest
            {
                MobileAction = "status",
                OperationId = request.OperationId
            }, cancellationToken);
            if (row is null) throw new HinebaCatalogOperationException("FORBIDDEN", "No tiene permiso para esta operación.", 403);
            if (row.OperationState == "CONFIRMED_CLEANUP_PENDING")
            {
                await CleanupPreviousPhotoAsync(userId, applicationId, row, cancellationToken);
                row = await ExecuteSqlAsync(userId, applicationId, new CatalogInventoryMobileSqlRequest
                {
                    MobileAction = "status", OperationId = request.OperationId
                }, cancellationToken) ?? throw new HinebaCatalogUnavailableException();
            }
            else if (row.OperationState is "CONFLICT_CLEANUP_PENDING" or "FAILED_CLEANUP_PENDING")
            {
                await CleanupOperationPhotoAsync(userId, applicationId, row, cancellationToken);
                row = await ExecuteSqlAsync(userId, applicationId, new CatalogInventoryMobileSqlRequest
                {
                    MobileAction = "status", OperationId = request.OperationId
                }, cancellationToken) ?? throw new HinebaCatalogUnavailableException();
            }
            else if (row.OperationState == "EN_LIMPIEZA")
            {
                var isConfirmedCleanup = row.LastErrorCode == "CLEANUP_FROM_CONFIRMED_CLEANUP_PENDING";
                var firstPath = isConfirmedCleanup ? row.PreviousSmallImagePath : row.SmallImagePath;
                var secondPath = isConfirmedCleanup ? row.PreviousLargeImagePath : row.LargeImagePath;
                await FinishCleanupAsync(userId, applicationId, row, firstPath, secondPath, cancellationToken);
                row = await ExecuteSqlAsync(userId, applicationId, new CatalogInventoryMobileSqlRequest
                {
                    MobileAction = "status", OperationId = request.OperationId
                }, cancellationToken) ?? throw new HinebaCatalogUnavailableException();
            }
            return new HinebaInventoryMobileResult(ToResponse(row));
        }

        return await SaveAsync(userId, applicationId, request, cancellationToken);
    }

    private async Task<HinebaInventoryMobileResult> SaveAsync(
        Guid userId,
        Guid applicationId,
        CatalogInventoryMobileRequest request,
        CancellationToken cancellationToken)
    {
        var photo = request.Photo is null ? null : await InventoryTiming.RunAsync(_logger, "photo.read", () => ReadAndValidatePhotoAsync(request.Photo, cancellationToken));
        var thumbnail = photo is null ? null : await InventoryTiming.RunAsync(_logger, "photo.thumbnail", () => CreateSmallThumbnailAsync(photo, cancellationToken));
        var hasQuantityChange = request.ExpectedOnHandQuantity != request.TargetOnHandQuantity;
        if (!hasQuantityChange && photo is null)
            return new HinebaInventoryMobileResult(new CatalogInventoryMobileResponse(
                "NO_OP", request.ProductId, request.OperationId, null, request.ExpectedOnHandQuantity,
                null, null, false, null, "NO_OP"));

        var photoHash = photo is null ? null : SHA256.HashData(photo);
        var productId = request.ProductId!.Value;
        var operationId = request.OperationId!.Value;
        var baseName = $"hineba/inventario/{productId}/{operationId:D}";
        var smallName = photo is null ? null : baseName + "/small.jpg";
        var largeName = photo is null ? null : baseName + "/large.jpg";
        string? smallPath;
        string? largePath;
        try
        {
            smallPath = smallName is null ? null : blobStorage.GetInventoryBlobUri(smallName).ToString();
            largePath = largeName is null ? null : blobStorage.GetInventoryBlobUri(largeName).ToString();
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        { throw new HinebaCatalogUnavailableException(); }

        var reservation = await ExecuteSqlAsync(userId, applicationId, new CatalogInventoryMobileSqlRequest
        {
            MobileAction = "reserve",
            OperationId = operationId,
            ProductId = productId,
            ExpectedOnHandQuantity = request.ExpectedOnHandQuantity,
            TargetOnHandQuantity = request.TargetOnHandQuantity,
            HasPhoto = photo is not null,
            PhotoSha256 = photoHash,
            SmallImagePath = smallPath,
            LargeImagePath = largePath
        }, cancellationToken);
        if (reservation is null) throw new HinebaCatalogOperationException("FORBIDDEN", "No tiene permiso para esta operación.", 403);
        if (reservation.Outcome is "CONFLICT" or "BUSY")
            return new HinebaInventoryMobileResult(ToResponse(reservation));
        if (reservation.Outcome is "CONFIRMED" or "REPLAY")
        {
            if (reservation.OperationState == "CONFIRMED_CLEANUP_PENDING")
            {
                await CleanupPreviousPhotoAsync(userId, applicationId, reservation, cancellationToken);
                var status = await ExecuteSqlAsync(userId, applicationId, new CatalogInventoryMobileSqlRequest
                {
                    MobileAction = "status", OperationId = operationId
                }, cancellationToken) ?? throw new HinebaCatalogUnavailableException();
                return new HinebaInventoryMobileResult(ToResponse(status));
            }
            return new HinebaInventoryMobileResult(ToResponse(reservation));
        }
        if (reservation.Outcome is not ("RESERVED" or "UPLOADED")
            || reservation.LeaseToken is null || reservation.LeaseGeneration is null)
            throw new HinebaCatalogOperationException("CONFLICT", "La operación requiere revisión antes de reintentar.", 409);

        var confirmStarted = false;
        try
        {
            if (photo is not null)
            {
                var thumbnailHash = SHA256.HashData(thumbnail!);
                _ = await InventoryTiming.RunAsync(_logger, "photo.upload-small", () => UploadOrMatchAsync(thumbnail!, smallName!, smallPath!, thumbnailHash, cancellationToken));
                _ = await InventoryTiming.RunAsync(_logger, "photo.upload-large", () => UploadOrMatchAsync(photo, largeName!, largePath!, photoHash!, cancellationToken));

                var uploadedRow = await ExecuteSqlAsync(userId, applicationId, new CatalogInventoryMobileSqlRequest
                {
                    MobileAction = "uploaded", OperationId = operationId, ProductId = productId,
                    LeaseToken = reservation.LeaseToken, LeaseGeneration = reservation.LeaseGeneration,
                    SmallImagePath = smallPath, LargeImagePath = largePath
                }, cancellationToken);
                if (uploadedRow?.Outcome != "UPLOADED")
                    throw new HinebaCatalogOperationException("CONFLICT", "La operación dejó de tener una reserva vigente.", 409);
            }

            confirmStarted = true;
            var confirmed = await ExecuteSqlAsync(userId, applicationId, new CatalogInventoryMobileSqlRequest
            {
                MobileAction = "confirm", OperationId = operationId, ProductId = productId,
                LeaseToken = reservation.LeaseToken, LeaseGeneration = reservation.LeaseGeneration
            }, cancellationToken);
            if (confirmed is null) throw new HinebaCatalogOperationException("FORBIDDEN", "No tiene permiso para esta operación.", 403);
            if (confirmed.Outcome is "CONFLICT" or "CONFLICT_PENDING_CLEANUP")
            {
                if (confirmed.OperationState == "CONFLICT_CLEANUP_PENDING")
                    await CleanupOperationPhotoAsync(userId, applicationId, confirmed, cancellationToken);
                return new HinebaInventoryMobileResult(ToResponse(confirmed));
            }
            if (confirmed.Outcome is not ("APPLIED" or "CONFIRMED" or "REPLAY"))
                throw new HinebaCatalogOperationException("CONFLICT", "La operación requiere revisión antes de reintentar.", 409);

            await CleanupPreviousPhotoAsync(userId, applicationId, confirmed, cancellationToken);
            if (confirmed.OperationState == "CONFIRMED_CLEANUP_PENDING")
            {
                var status = await ExecuteSqlAsync(userId, applicationId, new CatalogInventoryMobileSqlRequest
                {
                    MobileAction = "status", OperationId = operationId
                }, cancellationToken) ?? throw new HinebaCatalogUnavailableException();
                return new HinebaInventoryMobileResult(ToResponse(status));
            }
            return new HinebaInventoryMobileResult(ToResponse(confirmed));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            /* Before confirm, fail the durable reservation then clean conditionally; after confirm, outcome may be unknown. */
            if (!confirmStarted)
                await FailAndCleanAsync(userId, applicationId, reservation, cancellationToken);
            if (exception is HinebaCatalogOperationException) throw;
            if (confirmStarted)
                throw new HinebaCatalogUnavailableException();
            throw exception is HinebaCatalogUnavailableException
                ? exception
                : new HinebaCatalogUnavailableException();
        }
    }

    private async Task<(string Url, ETag ETag)> UploadOrMatchAsync(
        byte[] bytes, string blobName, string expectedUrl, byte[] digest, CancellationToken cancellationToken)
    {
        try
        {
            await using var content = new MemoryStream(bytes, writable: false);
            var uploaded = await blobStorage.UploadInventoryBlobIfAbsentAsync(content, blobName, cancellationToken);
            return (uploaded.Uri.ToString(), uploaded.ETag);
        }
        catch (RequestFailedException exception) when (exception.Status == 412)
        {
            var existing = await blobStorage.DownloadInventoryBlobAsync(expectedUrl, cancellationToken);
            var etag = await blobStorage.GetInventoryBlobETagAsync(expectedUrl, cancellationToken);
            if (existing is null || etag is null || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(existing), digest))
                throw new HinebaCatalogOperationException("CONFLICT", "El objeto reservado no coincide con la operación.", 409);
            return (expectedUrl, etag.Value);
        }
    }

    private async Task FailAndCleanAsync(
        Guid userId, Guid applicationId, CatalogInventoryMobileSqlRow reservation, CancellationToken cancellationToken)
    {
        try
        {
            var failed = await ExecuteSqlAsync(userId, applicationId, new CatalogInventoryMobileSqlRequest
            {
                MobileAction = "fail", OperationId = reservation.OperationId, ProductId = reservation.ProductId,
                LeaseToken = reservation.LeaseToken, LeaseGeneration = reservation.LeaseGeneration
            }, cancellationToken);
            if (failed is not null && failed.OperationState == "FAILED_CLEANUP_PENDING")
                await CleanupOperationPhotoAsync(userId, applicationId, failed, cancellationToken);
        }
        catch
        {
            /* SQL outcome unknown: do not delete a blob. */
        }
    }

    private async Task CleanupPreviousPhotoAsync(
        Guid userId, Guid applicationId, CatalogInventoryMobileSqlRow confirmed, CancellationToken cancellationToken)
    {
        if (confirmed.OperationState != "CONFIRMED_CLEANUP_PENDING") return;
        await CleanupPathsAsync(userId, applicationId, confirmed,
            confirmed.PreviousSmallImagePath, confirmed.PreviousLargeImagePath, cancellationToken);
    }

    private async Task CleanupOperationPhotoAsync(
        Guid userId, Guid applicationId, CatalogInventoryMobileSqlRow failed, CancellationToken cancellationToken)
    {
        await CleanupPathsAsync(userId, applicationId, failed,
            failed.SmallImagePath, failed.LargeImagePath, cancellationToken);
    }

    private async Task CleanupPathsAsync(
        Guid userId, Guid applicationId, CatalogInventoryMobileSqlRow operation,
        string? firstPath, string? secondPath, CancellationToken cancellationToken)
    {
        using var cleanupTiming = InventoryTiming.Measure(_logger, "photo.cleanup");
        var cleaning = await ExecuteSqlAsync(userId, applicationId, new CatalogInventoryMobileSqlRequest
        {
            MobileAction = "cleanup-start", OperationId = operation.OperationId,
            LeaseToken = operation.LeaseToken, LeaseGeneration = operation.LeaseGeneration
        }, cancellationToken);
        if (cleaning?.OperationState != "EN_LIMPIEZA" || cleaning.LeaseToken is null || cleaning.LeaseGeneration is null)
            throw new HinebaCatalogUnavailableException();

        await FinishCleanupAsync(userId, applicationId, cleaning, firstPath, secondPath, cancellationToken);
    }

    private async Task FinishCleanupAsync(
        Guid userId, Guid applicationId, CatalogInventoryMobileSqlRow cleaning,
        string? firstPath, string? secondPath, CancellationToken cancellationToken)
    {
        if (cleaning.LeaseToken is null || cleaning.LeaseGeneration is null)
            throw new HinebaCatalogUnavailableException();

        foreach (var path in new[] { firstPath, secondPath }.Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.Ordinal))
        {
            var etag = await blobStorage.GetInventoryBlobETagAsync(path!, cancellationToken);
            if (etag.HasValue && !await blobStorage.DeleteInventoryBlobIfMatchAsync(path!, etag.Value, cancellationToken))
                throw new HinebaCatalogUnavailableException();
        }

        var completed = await ExecuteSqlAsync(userId, applicationId, new CatalogInventoryMobileSqlRequest
        {
            MobileAction = "cleanup-complete", OperationId = cleaning.OperationId,
            LeaseToken = cleaning.LeaseToken, LeaseGeneration = cleaning.LeaseGeneration
        }, cancellationToken);
        if (completed is null) throw new HinebaCatalogUnavailableException();
    }

    private Task<CatalogInventoryMobileSqlRow?> ExecuteSqlAsync(
        Guid userId, Guid applicationId, CatalogInventoryMobileSqlRequest request, CancellationToken cancellationToken) =>
        InventoryTiming.RunAsync(_logger, "mobile." + InventoryTiming.MobileStage(request.MobileAction),
            () => repository.ExecuteInventoryMobileActionAsync(userId, applicationId, request, cancellationToken));

    private static CatalogInventoryMobileResponse ToResponse(CatalogInventoryMobileSqlRow row) => new(
        row.Outcome, row.ProductId, row.OperationId, row.MovementId, row.OnHandQuantity,
        row.LeaseToken, row.LeaseGeneration, row.HasPhoto, row.ImageId, row.OperationState);

    private static async Task<byte[]> ReadAndValidatePhotoAsync(IFormFile photo, CancellationToken cancellationToken)
    {
        if (photo.Length is <= 0 or > MaxPhotoBytes)
            throw new HinebaCatalogOperationException("INVALID_REQUEST", "La fotografía debe medir entre 1 byte y 1 MiB.", 400);
        await using var stream = photo.OpenReadStream();
        using var output = new MemoryStream((int)photo.Length);
        var buffer = new byte[32 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (output.Length + read > MaxPhotoBytes)
                throw new HinebaCatalogOperationException("INVALID_REQUEST", "La fotografía no puede exceder 1 MiB.", 400);
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
        var bytes = output.ToArray();
        if (!JpegInventoryImageProbe.TryReadDimensions(bytes, out var width, out var height)
            || width > 1600 || height > 1600)
            throw new HinebaCatalogOperationException("INVALID_REQUEST", "La fotografía debe ser JPEG de hasta 1600 × 1600 píxeles.", 400);
        return bytes;
    }

    private static async Task<byte[]> CreateSmallThumbnailAsync(byte[] jpeg, CancellationToken cancellationToken)
    {
        await using var source = new MemoryStream(jpeg, writable: false);
        using var image = await Image.LoadAsync(source, cancellationToken);
        image.Mutate(context => context.Resize(new ResizeOptions
        {
            Size = new Size(360, 360),
            Mode = ResizeMode.Crop,
            Position = AnchorPositionMode.Center
        }));

        await using var output = new MemoryStream();
        await image.SaveAsJpegAsync(output, new JpegEncoder { Quality = 80 }, cancellationToken);
        return output.ToArray();
    }
}

internal static class JpegInventoryImageProbe
{
    public static bool TryReadDimensions(ReadOnlySpan<byte> image, out int width, out int height)
    {
        width = height = 0;
        if (image.Length < 12 || image[0] != 0xFF || image[1] != 0xD8
            || image[^2] != 0xFF || image[^1] != 0xD9)
            return false;

        var offset = 2;
        while (offset + 4 <= image.Length - 2)
        {
            if (image[offset++] != 0xFF) return false;
            while (offset < image.Length && image[offset] == 0xFF) offset++;
            if (offset >= image.Length) return false;
            var marker = image[offset++];
            if (marker is 0xD8 or 0x01 or >= 0xD0 and <= 0xD7) continue;
            if (marker == 0xDA) return width > 0 && height > 0;
            if (offset + 2 > image.Length) return false;
            var segmentLength = image[offset] << 8 | image[offset + 1];
            if (segmentLength < 2 || offset + segmentLength > image.Length) return false;
            if (marker is 0xC0 or 0xC1 or 0xC2 or 0xC3 or 0xC5 or 0xC6 or 0xC7 or 0xC9 or 0xCA or 0xCB or 0xCD or 0xCE or 0xCF)
            {
                if (segmentLength < 8) return false;
                height = image[offset + 3] << 8 | image[offset + 4];
                width = image[offset + 5] << 8 | image[offset + 6];
                if (width <= 0 || height <= 0) return false;
            }
            offset += segmentLength;
        }
        return false;
    }
}
