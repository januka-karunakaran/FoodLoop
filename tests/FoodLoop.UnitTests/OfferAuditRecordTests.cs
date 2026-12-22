using System.Reflection;
using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.UnitTests;

public sealed class OfferAuditRecordTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 16, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void OfferAuditRecord_ShouldExposeImmutableApplicationApiWithNoPublicSetters()
    {
        var properties = typeof(OfferAuditRecord).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        Assert.NotEmpty(properties);

        foreach (var prop in properties)
        {
            Assert.False(prop.SetMethod?.IsPublic == true, $"Property '{prop.Name}' must not have a public setter.");
        }

        var record = OfferAuditRecord.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            OfferAuditEventType.DraftCreated,
            null,
            FoodOfferStatus.Draft,
            null,
            10m,
            null,
            0m,
            "Created draft",
            FixedNow);

        Assert.NotEqual(Guid.Empty, record.Id);
        Assert.Equal("Created draft", record.Summary);
    }

    [Theory]
    [InlineData(EntityState.Modified)]
    [InlineData(EntityState.Deleted)]
    public async Task OffersDbContext_ShouldRejectModificationOrDeletionOfAuditRecords(EntityState forbiddenState)
    {
        var options = new DbContextOptionsBuilder<OffersDbContext>()
            .UseNpgsql("Host=localhost;Database=unused", npgsql => npgsql.UseNetTopologySuite())
            .Options;
        await using var db = new OffersDbContext(options);

        var record = OfferAuditRecord.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            OfferAuditEventType.Published,
            FoodOfferStatus.Draft,
            FoodOfferStatus.Published,
            10m,
            10m,
            0m,
            0m,
            "Published",
            FixedNow);

        db.Attach(record);
        db.Entry(record).State = forbiddenState;

        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
}
