namespace FoodLoop.Modules.Organizations.Domain;

/// <summary>
/// Metadata for a private verification document uploaded by an organization for admin review.
/// </summary>
public sealed class VerificationEvidence
{
    public const long MaxFileSizeBytes = 5 * 1024 * 1024;
    public const int MaxFileNameLength = 255;

    private static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/pdf",
        "image/png",
        "image/jpeg"
    };

    private static readonly Dictionary<string, string> ExtensionToContentType = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg"
    };

    private VerificationEvidence()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid UploadedByAccountId { get; private set; }

    public string OriginalFileName { get; private set; } = string.Empty;

    public string ContentType { get; private set; } = string.Empty;

    public long FileSizeBytes { get; private set; }

    public string Sha256Hex { get; private set; } = string.Empty;

    public string StorageKey { get; private set; } = string.Empty;

    public DateTimeOffset UploadedAtUtc { get; private set; }

    public static bool IsValidEvidenceFile(
        string? fileName,
        string? contentType,
        ReadOnlySpan<byte> headerBytes,
        long fileSizeBytes,
        out string sanitizedFileName,
        out string normalizedContentType,
        out string failureReason)
    {
        sanitizedFileName = string.Empty;
        normalizedContentType = string.Empty;

        if (fileSizeBytes <= 0)
        {
            failureReason = "Evidence file cannot be empty.";
            return false;
        }

        if (fileSizeBytes > MaxFileSizeBytes)
        {
            failureReason = $"Evidence file cannot exceed {MaxFileSizeBytes / (1024 * 1024)} MiB.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(fileName))
        {
            failureReason = "Evidence file name is required.";
            return false;
        }

        var baseName = Path.GetFileName(fileName.Trim());
        if (string.IsNullOrWhiteSpace(baseName) || baseName.Contains("..", StringComparison.Ordinal))
        {
            failureReason = "Evidence file name is invalid.";
            return false;
        }

        if (baseName.Length > MaxFileNameLength)
        {
            failureReason = $"Evidence file name cannot exceed {MaxFileNameLength} characters.";
            return false;
        }

        var extension = Path.GetExtension(baseName);
        if (!ExtensionToContentType.TryGetValue(extension, out var expectedContentType))
        {
            failureReason = "Only PDF, PNG, and JPEG evidence files are permitted.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(contentType) ||
            !AllowedContentTypes.Contains(contentType.Trim()) ||
            !string.Equals(contentType.Trim(), expectedContentType, StringComparison.OrdinalIgnoreCase))
        {
            failureReason = "File content type does not match the allowed file extension.";
            return false;
        }

        if (!HasValidMagicBytes(expectedContentType, headerBytes))
        {
            failureReason = "File signature does not match the declared file format.";
            return false;
        }

        sanitizedFileName = baseName;
        normalizedContentType = expectedContentType;
        failureReason = string.Empty;
        return true;
    }

    public static VerificationEvidence Create(
        Guid id,
        Guid organizationId,
        Guid uploadedByAccountId,
        string sanitizedFileName,
        string normalizedContentType,
        long fileSizeBytes,
        string sha256Hex,
        string storageKey,
        DateTimeOffset uploadedAtUtc)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Evidence Id cannot be empty.", nameof(id));
        }

        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (uploadedByAccountId == Guid.Empty)
        {
            throw new ArgumentException("UploadedByAccountId cannot be empty.", nameof(uploadedByAccountId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(sanitizedFileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedContentType);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256Hex);
        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);

        return new VerificationEvidence
        {
            Id = id,
            OrganizationId = organizationId,
            UploadedByAccountId = uploadedByAccountId,
            OriginalFileName = sanitizedFileName,
            ContentType = normalizedContentType,
            FileSizeBytes = fileSizeBytes,
            Sha256Hex = sha256Hex,
            StorageKey = storageKey,
            UploadedAtUtc = uploadedAtUtc
        };
    }

    private static bool HasValidMagicBytes(string contentType, ReadOnlySpan<byte> headerBytes) =>
        contentType switch
        {
            "application/pdf" => headerBytes.Length >= 5 &&
                                 headerBytes[0] == (byte)'%' &&
                                 headerBytes[1] == (byte)'P' &&
                                 headerBytes[2] == (byte)'D' &&
                                 headerBytes[3] == (byte)'F' &&
                                 headerBytes[4] == (byte)'-',
            "image/png" => headerBytes.Length >= 8 &&
                           headerBytes[0] == 0x89 &&
                           headerBytes[1] == 0x50 &&
                           headerBytes[2] == 0x4E &&
                           headerBytes[3] == 0x47 &&
                           headerBytes[4] == 0x0D &&
                           headerBytes[5] == 0x0A &&
                           headerBytes[6] == 0x1A &&
                           headerBytes[7] == 0x0A,
            "image/jpeg" => headerBytes.Length >= 3 &&
                            headerBytes[0] == 0xFF &&
                            headerBytes[1] == 0xD8 &&
                            headerBytes[2] == 0xFF,
            _ => false
        };
}
