namespace FoodLoop.Modules.Offers.Domain;

/// <summary>
/// Private photo metadata attached to a surplus food offer.
/// </summary>
public sealed class OfferPhoto
{
    public Guid Id { get; private set; }
    public Guid OfferId { get; private set; }
    public Guid DonorOrganizationId { get; private set; }
    public Guid UploadedByAccountId { get; private set; }
    public string ObjectKey { get; private set; } = string.Empty;
    public string OriginalFileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public string Sha256Hex { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? DeletedAtUtc { get; private set; }

    private OfferPhoto()
    {
    }

    public static OfferPhoto Create(
        Guid id,
        Guid offerId,
        Guid donorOrganizationId,
        Guid uploadedByAccountId,
        string objectKey,
        string originalFileName,
        string contentType,
        long sizeBytes,
        string sha256Hex,
        DateTimeOffset createdAtUtc)
    {
        return new OfferPhoto
        {
            Id = id,
            OfferId = offerId,
            DonorOrganizationId = donorOrganizationId,
            UploadedByAccountId = uploadedByAccountId,
            ObjectKey = objectKey,
            OriginalFileName = originalFileName,
            ContentType = contentType,
            SizeBytes = sizeBytes,
            Sha256Hex = sha256Hex,
            CreatedAtUtc = createdAtUtc
        };
    }

    public void MarkDeleted(DateTimeOffset deletedAtUtc)
    {
        DeletedAtUtc ??= deletedAtUtc;
    }
}
