using FoodLoop.Infrastructure.Storage;
using FoodLoop.Modules.Offers.Domain;

namespace FoodLoop.UnitTests;

public sealed class OfferPhotoLifecycleTests
{
    [Fact]
    public void OfferPhoto_MarkDeleted_IsIdempotent()
    {
        var created = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
        var deletedFirst = created.AddMinutes(5);
        var deletedSecond = created.AddMinutes(10);

        var photo = OfferPhoto.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "offers/abc/photos/p1.jpg",
            "p1.jpg",
            "image/jpeg",
            128,
            new string('a', 64),
            created);

        Assert.Null(photo.DeletedAtUtc);

        photo.MarkDeleted(deletedFirst);
        Assert.Equal(deletedFirst, photo.DeletedAtUtc);

        photo.MarkDeleted(deletedSecond);
        Assert.Equal(deletedFirst, photo.DeletedAtUtc);
    }

    [Fact]
    public void KeyValidator_IsolatesPhotoKeysByOfferId()
    {
        var offerA = Guid.NewGuid();
        var offerB = Guid.NewGuid();
        var keyA = $"offers/{offerA:N}/photos/{Guid.NewGuid():N}.jpg";

        PrivateObjectKeyValidator.EnsureScopeAccess(keyA, $"offers/{offerA:N}/photos");

        Assert.Throws<UnauthorizedAccessException>(() =>
            PrivateObjectKeyValidator.EnsureScopeAccess(keyA, $"offers/{offerB:N}/photos"));
    }
}
