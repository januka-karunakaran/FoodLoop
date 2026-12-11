using FoodLoop.Modules.Organizations.Domain;

namespace FoodLoop.UnitTests;

public sealed class VerificationEvidenceTests
{
    private static readonly byte[] ValidPdfHeader = "%PDF-1.7\n"u8.ToArray();
    private static readonly byte[] ValidPngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00];
    private static readonly byte[] ValidJpegHeader = [0xFF, 0xD8, 0xFF, 0xE0, 0x00];

    [Fact]
    public void IsValidEvidenceFile_WithValidPdfPngJpeg_ShouldSucceedAndSanitizePath()
    {
        Assert.True(VerificationEvidence.IsValidEvidenceFile(
            "../../secret/registration.pdf",
            "application/pdf",
            ValidPdfHeader,
            1024,
            out var sanitizedPdf,
            out var typePdf,
            out _));
        Assert.Equal("registration.pdf", sanitizedPdf);
        Assert.Equal("application/pdf", typePdf);

        Assert.True(VerificationEvidence.IsValidEvidenceFile(
            "permit.png",
            "image/png",
            ValidPngHeader,
            2048,
            out _,
            out var typePng,
            out _));
        Assert.Equal("image/png", typePng);

        Assert.True(VerificationEvidence.IsValidEvidenceFile(
            "license.jpg",
            "image/jpeg",
            ValidJpegHeader,
            2048,
            out _,
            out var typeJpg,
            out _));
        Assert.Equal("image/jpeg", typeJpg);
    }

    [Fact]
    public void IsValidEvidenceFile_WithSpoofedMagicBytesOrDisallowedExtension_ShouldFail()
    {
        var fakePdfBytes = "<html>not a pdf</html>"u8.ToArray();
        Assert.False(VerificationEvidence.IsValidEvidenceFile(
            "spoofed.pdf",
            "application/pdf",
            fakePdfBytes,
            fakePdfBytes.Length,
            out _,
            out _,
            out var reason));
        Assert.Contains("signature", reason, StringComparison.OrdinalIgnoreCase);

        Assert.False(VerificationEvidence.IsValidEvidenceFile(
            "malware.exe",
            "application/octet-stream",
            ValidPdfHeader,
            1024,
            out _,
            out _,
            out _));

        Assert.False(VerificationEvidence.IsValidEvidenceFile(
            "empty.pdf",
            "application/pdf",
            [],
            0,
            out _,
            out _,
            out _));

        Assert.False(VerificationEvidence.IsValidEvidenceFile(
            "huge.pdf",
            "application/pdf",
            ValidPdfHeader,
            VerificationEvidence.MaxFileSizeBytes + 1,
            out _,
            out _,
            out _));
    }
}
