using System.Text;
using FoodLoop.Modules.Offers.Application;

namespace FoodLoop.UnitTests;

public sealed class OfferPhotoValidatorTests
{
    private static readonly byte[] ValidJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46];
    private static readonly byte[] ValidPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00];
    private static readonly byte[] ValidWebp = [0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50];

    [Fact]
    public async Task ValidateAsync_AcceptsValidJpegPngWebp()
    {
        await using var jpegStream = new MemoryStream(ValidJpeg);
        var jpeg = await OfferPhotoValidator.ValidateAsync("meal.jpg", "image/jpeg", jpegStream, 1024, CancellationToken.None);
        Assert.True(jpeg.IsSuccess);
        Assert.Equal("image/jpeg", jpeg.Value.CanonicalContentType);
        Assert.Equal(".jpg", jpeg.Value.CanonicalExtension);

        await using var pngStream = new MemoryStream(ValidPng);
        var png = await OfferPhotoValidator.ValidateAsync("meal.png", "image/png", pngStream, 1024, CancellationToken.None);
        Assert.True(png.IsSuccess);
        Assert.Equal("image/png", png.Value.CanonicalContentType);
        Assert.Equal(".png", png.Value.CanonicalExtension);

        await using var webpStream = new MemoryStream(ValidWebp);
        var webp = await OfferPhotoValidator.ValidateAsync("meal.webp", "image/webp", webpStream, 1024, CancellationToken.None);
        Assert.True(webp.IsSuccess);
        Assert.Equal("image/webp", webp.Value.CanonicalContentType);
        Assert.Equal(".webp", webp.Value.CanonicalExtension);
    }

    [Fact]
    public async Task ValidateAsync_RejectsEmptyAndOversized()
    {
        await using var empty = new MemoryStream([]);
        var emptyResult = await OfferPhotoValidator.ValidateAsync("a.jpg", "image/jpeg", empty, 1024, CancellationToken.None);
        Assert.True(emptyResult.IsFailure);
        Assert.Equal("offers.photo_empty", emptyResult.Error.Code);

        await using var oversized = new MemoryStream(new byte[2048]);
        var bigResult = await OfferPhotoValidator.ValidateAsync("a.jpg", "image/jpeg", oversized, 1024, CancellationToken.None);
        Assert.True(bigResult.IsFailure);
        Assert.Equal("offers.photo_too_large", bigResult.Error.Code);
    }

    [Fact]
    public async Task ValidateAsync_RejectsUnsupportedAndSpoofedContent()
    {
        await using var svgStream = new MemoryStream(Encoding.UTF8.GetBytes("<svg></svg>"));
        var svgResult = await OfferPhotoValidator.ValidateAsync("xss.svg", "image/svg+xml", svgStream, 1024, CancellationToken.None);
        Assert.True(svgResult.IsFailure);
        Assert.Equal("offers.photo_unsupported_type", svgResult.Error.Code);

        await using var htmlDisguised = new MemoryStream(Encoding.UTF8.GetBytes("<html><script>alert(1)</script></html>"));
        var spoofResult = await OfferPhotoValidator.ValidateAsync("evil.jpg", "image/jpeg", htmlDisguised, 1024, CancellationToken.None);
        Assert.True(spoofResult.IsFailure);
        Assert.Equal("offers.photo_invalid_content", spoofResult.Error.Code);

        await using var pngAsJpeg = new MemoryStream(ValidPng);
        var mismatchResult = await OfferPhotoValidator.ValidateAsync("mismatch.jpg", "image/jpeg", pngAsJpeg, 1024, CancellationToken.None);
        Assert.True(mismatchResult.IsFailure);
        Assert.Equal("offers.photo_content_mismatch", mismatchResult.Error.Code);
    }
}
