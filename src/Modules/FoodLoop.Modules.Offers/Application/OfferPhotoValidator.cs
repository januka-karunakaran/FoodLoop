using FoodLoop.SharedKernel;

namespace FoodLoop.Modules.Offers.Application;

public sealed class OfferPhotoUploadOptions
{
    public const string SectionName = "OfferPhotos";

    public long MaxFileSizeBytes { get; set; } = 5 * 1024 * 1024;

    public int MaxPhotosPerOffer { get; set; } = 5;
}

public sealed record ValidatedOfferPhotoContent(
    string SanitizedFileName,
    string CanonicalContentType,
    string CanonicalExtension,
    byte[] Bytes);

/// <summary>
/// Validates offer photo file size, extension, declared MIME type, and binary magic bytes.
/// </summary>
public static class OfferPhotoValidator
{
    private static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/jpg",
        "image/png",
        "image/webp"
    };

    public static async Task<Result<ValidatedOfferPhotoContent>> ValidateAsync(
        string fileName,
        string declaredContentType,
        Stream content,
        long maxFileSizeBytes,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return Result.Failure<ValidatedOfferPhotoContent>(
                new Error("offers.photo_invalid_filename", "Photo file name is required."));
        }

        var sanitizedName = Path.GetFileName(fileName.Trim());
        if (sanitizedName.Length > 255)
        {
            sanitizedName = sanitizedName[..255];
        }

        if (string.IsNullOrWhiteSpace(declaredContentType) || !AllowedContentTypes.Contains(declaredContentType.Trim()))
        {
            return Result.Failure<ValidatedOfferPhotoContent>(
                new Error("offers.photo_unsupported_type", "Only JPEG, PNG, and WEBP images are supported."));
        }

        if (content.CanSeek && content.Length > maxFileSizeBytes)
        {
            return Result.Failure<ValidatedOfferPhotoContent>(
                new Error("offers.photo_too_large", $"Photo exceeds maximum size of {maxFileSizeBytes} bytes."));
        }

        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        long totalRead = 0;
        int read;
        while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
        {
            totalRead += read;
            if (totalRead > maxFileSizeBytes)
            {
                return Result.Failure<ValidatedOfferPhotoContent>(
                    new Error("offers.photo_too_large", $"Photo exceeds maximum size of {maxFileSizeBytes} bytes."));
            }

            await ms.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        if (totalRead == 0)
        {
            return Result.Failure<ValidatedOfferPhotoContent>(
                new Error("offers.photo_empty", "Photo file cannot be empty."));
        }

        var bytes = ms.ToArray();
        var detected = DetectImageFormat(bytes);
        if (detected is null)
        {
            return Result.Failure<ValidatedOfferPhotoContent>(
                new Error("offers.photo_invalid_content", "File content is not a valid JPEG, PNG, or WEBP image."));
        }

        var (canonicalContentType, canonicalExtension) = detected.Value;
        var normalizedDeclared = declaredContentType.Trim().Equals("image/jpg", StringComparison.OrdinalIgnoreCase)
            ? "image/jpeg"
            : declaredContentType.Trim().ToLowerInvariant();

        if (!string.Equals(normalizedDeclared, canonicalContentType, StringComparison.Ordinal))
        {
            return Result.Failure<ValidatedOfferPhotoContent>(
                new Error("offers.photo_content_mismatch", "Declared content type does not match actual image content."));
        }

        return Result.Success(new ValidatedOfferPhotoContent(
            sanitizedName,
            canonicalContentType,
            canonicalExtension,
            bytes));
    }

    private static (string ContentType, string Extension)? DetectImageFormat(ReadOnlySpan<byte> bytes)
    {
        // JPEG: FF D8 FF
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return ("image/jpeg", ".jpg");
        }

        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (bytes.Length >= 8
            && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
            && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
        {
            return ("image/png", ".png");
        }

        // WEBP: "RIFF" .... "WEBP"
        if (bytes.Length >= 12
            && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46
            && bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
        {
            return ("image/webp", ".webp");
        }

        return null;
    }
}
