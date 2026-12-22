using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.UnitTests;

public sealed class ClaimPersistenceConstraintsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateReserved_ValidatesQuantitiesAndDeadlines()
    {
        var claim = Claim.CreateReserved(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            5.250m,
            "Loaf",
            Now.AddHours(4),
            Now.AddHours(1),
            "idem-1",
            "fp-1",
            Now);

        Assert.Equal(ClaimStatus.Reserved, claim.Status);
        Assert.Equal(5.250m, claim.ClaimedQuantity);
        Assert.Equal(1, claim.ConcurrencyVersion);

        Assert.Throws<ArgumentOutOfRangeException>(() => Claim.CreateReserved(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            0m, "Loaf", Now.AddHours(4), Now.AddHours(1), null, null, Now));

        Assert.Throws<ArgumentOutOfRangeException>(() => Claim.CreateReserved(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            1.2345m, "Loaf", Now.AddHours(4), Now.AddHours(1), null, null, Now));

        Assert.Throws<ArgumentException>(() => Claim.CreateReserved(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            1m, "Loaf", Now.AddHours(1), Now.AddHours(2), null, null, Now));
    }

    [Theory]
    [InlineData(EntityState.Modified)]
    [InlineData(EntityState.Deleted)]
    public async Task ClaimsDbContext_RejectsMutationOrDeletionOfAuditRecords(EntityState forbiddenState)
    {
        var options = new DbContextOptionsBuilder<ClaimsDbContext>()
            .UseNpgsql("Host=localhost;Database=unused")
            .Options;
        await using var db = new ClaimsDbContext(options);

        var audit = ClaimAuditRecord.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "ClaimCreated",
            null,
            ClaimStatus.Reserved,
            5m,
            "Created",
            Now);

        db.Attach(audit);
        db.Entry(audit).State = forbiddenState;

        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
}
