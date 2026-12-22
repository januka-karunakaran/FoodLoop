using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FoodLoop.Modules.Offers.Application;

public sealed record OfferPhotoMetadataResponse(
    Guid Id,
    Guid OfferId,
    string FileName,
    string ContentType,
    long SizeBytes,
    string Sha256Hex,
    DateTimeOffset CreatedAtUtc);

public interface IOfferPhotoService
{
    Task<Result<OfferPhotoMetadataResponse>> UploadAsync(
        Guid offerId,
        Guid actorAccountId,
        string fileName,
        string declaredContentType,
        Stream content,
        CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<OfferPhotoMetadataResponse>>> ListMetadataAsync(
        Guid offerId,
        CancellationToken cancellationToken);

    Task<Result<StoredObjectContent>> GetPhotoContentAsync(
        Guid offerId,
        Guid photoId,
        Guid actorAccountId,
        bool isAdmin,
        CancellationToken cancellationToken);

    Task<Result> DeletePhotoAsync(
        Guid offerId,
        Guid photoId,
        Guid actorAccountId,
        CancellationToken cancellationToken);

    Task<int> CleanupDeletedPhotosAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Manages offer photo metadata persistence, content validation, and donor ownership enforcement.
/// </summary>
public sealed class OfferPhotoService(
    OffersDbContext dbContext,
    IDonorOrganizationGuard donorOrganizationGuard,
    IPrivateObjectStorage objectStorage,
    IOfferAuditLogger auditLogger,
    IOptions<OfferPhotoUploadOptions> options,
    TimeProvider timeProvider) : IOfferPhotoService
{
    public async Task<Result<OfferPhotoMetadataResponse>> UploadAsync(
        Guid offerId,
        Guid actorAccountId,
        string fileName,
        string declaredContentType,
        Stream content,
        CancellationToken cancellationToken)
    {
        var offer = await dbContext.FoodOffers
            .FirstOrDefaultAsync(o => o.Id == offerId, cancellationToken);
        if (offer is null)
        {
            return Result.Failure<OfferPhotoMetadataResponse>(
                new Error("offers.not_found", $"Offer '{offerId}' was not found."));
        }

        var access = await donorOrganizationGuard.CheckDraftAccessAsync(
            offer.DonorOrganizationId,
            actorAccountId,
            cancellationToken);
        if (access.Status != DonorOfferAccessStatus.Allowed)
        {
            return Result.Failure<OfferPhotoMetadataResponse>(
                new Error("offers.photo_forbidden", access.FailureReason ?? "Only active members of the owning donor organization can upload offer photos."));
        }

        var activeCount = await dbContext.OfferPhotos
            .CountAsync(p => p.OfferId == offerId && p.DeletedAtUtc == null, cancellationToken);
        if (activeCount >= options.Value.MaxPhotosPerOffer)
        {
            return Result.Failure<OfferPhotoMetadataResponse>(
                new Error("offers.photo_limit_exceeded", $"Maximum of {options.Value.MaxPhotosPerOffer} photos per offer reached."));
        }

        var validation = await OfferPhotoValidator.ValidateAsync(
            fileName,
            declaredContentType,
            content,
            options.Value.MaxFileSizeBytes,
            cancellationToken);
        if (validation.IsFailure)
        {
            return Result.Failure<OfferPhotoMetadataResponse>(validation.Error);
        }

        var photoId = Guid.NewGuid();
        var objectKey = $"offers/{offerId:N}/photos/{photoId:N}{validation.Value.CanonicalExtension}";
        await using var uploadStream = new MemoryStream(validation.Value.Bytes, writable: false);
        var stored = await objectStorage.PutPrivateObjectAsync(
            objectKey,
            uploadStream,
            validation.Value.CanonicalContentType,
            cancellationToken);

        var now = timeProvider.GetUtcNow();
        var photo = OfferPhoto.Create(
            photoId,
            offerId,
            offer.DonorOrganizationId,
            actorAccountId,
            stored.ObjectKey,
            validation.Value.SanitizedFileName,
            stored.ContentType,
            stored.SizeBytes,
            stored.Sha256Hex,
            now);

        dbContext.OfferPhotos.Add(photo);
        auditLogger.Record(
            offer,
            actorAccountId,
            OfferAuditEventType.DraftUpdated,
            offer.Status,
            offer.TotalQuantity,
            offer.ReservedQuantity,
            $"Uploaded offer photo {photo.Id:N} ({photo.ContentType}, {photo.SizeBytes} bytes).");

        await dbContext.SaveChangesAsync(cancellationToken);

        return Result.Success(ToResponse(photo));
    }

    public async Task<Result<IReadOnlyList<OfferPhotoMetadataResponse>>> ListMetadataAsync(
        Guid offerId,
        CancellationToken cancellationToken)
    {
        var exists = await dbContext.FoodOffers
            .AsNoTracking()
            .AnyAsync(o => o.Id == offerId, cancellationToken);
        if (!exists)
        {
            return Result.Failure<IReadOnlyList<OfferPhotoMetadataResponse>>(
                new Error("offers.not_found", $"Offer '{offerId}' was not found."));
        }

        var photos = await dbContext.OfferPhotos
            .AsNoTracking()
            .Where(p => p.OfferId == offerId && p.DeletedAtUtc == null)
            .OrderBy(p => p.CreatedAtUtc)
            .Select(p => new OfferPhotoMetadataResponse(
                p.Id,
                p.OfferId,
                p.OriginalFileName,
                p.ContentType,
                p.SizeBytes,
                p.Sha256Hex,
                p.CreatedAtUtc))
            .ToListAsync(cancellationToken);

        return Result.Success<IReadOnlyList<OfferPhotoMetadataResponse>>(photos);
    }

    public async Task<Result<StoredObjectContent>> GetPhotoContentAsync(
        Guid offerId,
        Guid photoId,
        Guid actorAccountId,
        bool isAdmin,
        CancellationToken cancellationToken)
    {
        var offer = await dbContext.FoodOffers
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == offerId, cancellationToken);
        if (offer is null)
        {
            return Result.Failure<StoredObjectContent>(
                new Error("offers.not_found", $"Offer '{offerId}' was not found."));
        }

        if (!isAdmin && offer.Status is not (FoodOfferStatus.Published or FoodOfferStatus.PartiallyReserved or FoodOfferStatus.FullyReserved))
        {
            var access = await donorOrganizationGuard.CheckDraftAccessAsync(
                offer.DonorOrganizationId,
                actorAccountId,
                cancellationToken);
            if (access.Status != DonorOfferAccessStatus.Allowed)
            {
                return Result.Failure<StoredObjectContent>(
                    new Error("offers.photo_forbidden", "Only the owning donor organization or administrators can access non-public offer photos."));
            }
        }

        var photo = await dbContext.OfferPhotos
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == photoId && p.OfferId == offerId && p.DeletedAtUtc == null, cancellationToken);
        if (photo is null)
        {
            return Result.Failure<StoredObjectContent>(
                new Error("offers.photo_not_found", $"Photo '{photoId}' was not found for offer '{offerId}'."));
        }

        var expectedPrefix = $"offers/{offerId:N}/photos/";
        if (!photo.ObjectKey.StartsWith(expectedPrefix, StringComparison.Ordinal))
        {
            return Result.Failure<StoredObjectContent>(
                new Error("offers.photo_key_isolation_violation", "Photo object key does not match the expected offer scope."));
        }

        StoredObjectContent? stored;
        try
        {
            stored = await objectStorage.GetPrivateObjectAsync(photo.ObjectKey, cancellationToken);
        }
        catch (Exception)
        {
            return Result.Failure<StoredObjectContent>(
                new Error("offers.photo_storage_unavailable", "Unable to retrieve photo from private storage."));
        }

        if (stored is null)
        {
            return Result.Failure<StoredObjectContent>(
                new Error("offers.photo_blob_missing", "Photo binary object is missing from private storage."));
        }

        return Result.Success(stored);
    }

    public async Task<Result> DeletePhotoAsync(
        Guid offerId,
        Guid photoId,
        Guid actorAccountId,
        CancellationToken cancellationToken)
    {
        var offer = await dbContext.FoodOffers
            .FirstOrDefaultAsync(o => o.Id == offerId, cancellationToken);
        if (offer is null)
        {
            return Result.Failure(
                new Error("offers.not_found", $"Offer '{offerId}' was not found."));
        }

        var access = await donorOrganizationGuard.CheckDraftAccessAsync(
            offer.DonorOrganizationId,
            actorAccountId,
            cancellationToken);
        if (access.Status != DonorOfferAccessStatus.Allowed)
        {
            return Result.Failure(
                new Error("offers.photo_forbidden", access.FailureReason ?? "Only active members of the owning donor organization can delete offer photos."));
        }

        var photo = await dbContext.OfferPhotos
            .FirstOrDefaultAsync(p => p.Id == photoId && p.OfferId == offerId && p.DeletedAtUtc == null, cancellationToken);
        if (photo is null)
        {
            return Result.Failure(
                new Error("offers.photo_not_found", $"Photo '{photoId}' was not found for offer '{offerId}'."));
        }

        var expectedPrefix = $"offers/{offerId:N}/photos/";
        if (!photo.ObjectKey.StartsWith(expectedPrefix, StringComparison.Ordinal))
        {
            return Result.Failure(
                new Error("offers.photo_key_isolation_violation", "Photo object key does not match the expected offer scope."));
        }

        var now = timeProvider.GetUtcNow();
        photo.MarkDeleted(now);
        auditLogger.Record(
            offer,
            actorAccountId,
            OfferAuditEventType.DraftUpdated,
            offer.Status,
            offer.TotalQuantity,
            offer.ReservedQuantity,
            $"Marked offer photo {photo.Id:N} for deletion.");

        await dbContext.SaveChangesAsync(cancellationToken);

        try
        {
            await objectStorage.DeletePrivateObjectAsync(photo.ObjectKey, cancellationToken);
        }
        catch (Exception)
        {
            return Result.Failure(
                new Error("offers.photo_storage_delete_failed", "Photo metadata marked deleted, but physical object cleanup failed and will be retried."));
        }

        return Result.Success();
    }

    public async Task<int> CleanupDeletedPhotosAsync(CancellationToken cancellationToken)
    {
        var pending = await dbContext.OfferPhotos
            .Where(p => p.DeletedAtUtc != null)
            .OrderBy(p => p.DeletedAtUtc)
            .Take(100)
            .ToListAsync(cancellationToken);

        var cleanedCount = 0;
        foreach (var photo in pending)
        {
            var expectedPrefix = $"offers/{photo.OfferId:N}/photos/";
            if (!photo.ObjectKey.StartsWith(expectedPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            try
            {
                await objectStorage.DeletePrivateObjectAsync(photo.ObjectKey, cancellationToken);
                dbContext.OfferPhotos.Remove(photo);
                cleanedCount++;
            }
            catch (Exception)
            {
                // Leave row marked deleted so subsequent cleanup pass can retry.
            }
        }

        if (cleanedCount > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return cleanedCount;
    }

    private static OfferPhotoMetadataResponse ToResponse(OfferPhoto photo)
        => new(
            photo.Id,
            photo.OfferId,
            photo.OriginalFileName,
            photo.ContentType,
            photo.SizeBytes,
            photo.Sha256Hex,
            photo.CreatedAtUtc);
}
