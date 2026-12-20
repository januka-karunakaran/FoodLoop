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
