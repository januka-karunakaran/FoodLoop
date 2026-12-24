namespace FoodLoop.Modules.Moderation.Domain;

/// <summary>
/// Private evidence attachment metadata stored for an issue report investigation.
/// </summary>
public sealed class IssueEvidence
{
    public const long MaxFileSizeBytes = 5 * 1024 * 1024;
    public const int MaxObjectKeyLength = 512;
    public const int MaxContentTypeLength = 100;
    public const int MaxFileNameLength = 255;

    public static readonly IReadOnlyDictionary<string, string> AllowedExtensions =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["application/pdf"] = ".pdf",
            ["image/jpeg"] = ".jpg",
            ["image/png"] = ".png",
            ["image/webp"] = ".webp"
        };

    public Guid Id { get; private set; }
    public Guid IssueReportId { get; private set; }
    public Guid UploadedByAccountId { get; private set; }
    public string ObjectKey { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public string Sha256Hex { get; private set; } = string.Empty;
    public string OriginalFileName { get; private set; } = string.Empty;
    public DateTimeOffset UploadedAtUtc { get; private set; }

    private IssueEvidence()
    {
    }

    public static IssueEvidence Create(
        Guid id,
        Guid issueReportId,
        Guid uploadedByAccountId,
        string objectKey,
        string contentType,
        long sizeBytes,
        string sha256Hex,
        string originalFileName,
        DateTimeOffset uploadedAtUtc)
    {
        var safeName = Path.GetFileName(string.IsNullOrWhiteSpace(originalFileName) ? "evidence" : originalFileName.Trim());
        if (safeName.Length > MaxFileNameLength)
        {
            safeName = safeName[..MaxFileNameLength];
        }

        return new IssueEvidence
        {
            Id = id,
            IssueReportId = issueReportId,
            UploadedByAccountId = uploadedByAccountId,
            ObjectKey = objectKey,
            ContentType = contentType,
            SizeBytes = sizeBytes,
            Sha256Hex = sha256Hex,
            OriginalFileName = safeName,
            UploadedAtUtc = uploadedAtUtc
        };
    }

    public static bool HasValidMagicBytes(string contentType, ReadOnlySpan<byte> header)
    {
        if (contentType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase))
        {
            return header.Length >= 5 && header[0] == (byte)'%' && header[1] == (byte)'P' && header[2] == (byte)'D' && header[3] == (byte)'F' && header[4] == (byte)'-';
        }

        if (contentType.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase))
        {
            return header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;
        }

        if (contentType.Equals("image/png", StringComparison.OrdinalIgnoreCase))
        {
            return header.Length >= 4 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47;
        }

        if (contentType.Equals("image/webp", StringComparison.OrdinalIgnoreCase))
        {
            return header.Length >= 12
                && header[0] == (byte)'R' && header[1] == (byte)'I' && header[2] == (byte)'F' && header[3] == (byte)'F'
                && header[8] == (byte)'W' && header[9] == (byte)'E' && header[10] == (byte)'B' && header[11] == (byte)'P';
        }

        return false;
    }
}
