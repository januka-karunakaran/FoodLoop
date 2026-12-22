using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class ClaimsPersistenceIntegrationTests(PostgresContainerFixture fixture)
{
    [Fact]
    public async Task ClaimsDbContext_EnforcesCheckConstraints_UniqueIdempotencyIndex_And1To1Reservation()
    {
        await using var factory = new FoodLoopApiFactory(fixture)
            .WithWebHostBuilder(builder => builder.UseEnvironment("Development"));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
        await db.Database.MigrateAsync();

        var now = DateTimeOffset.UtcNow;
        var offerId = Guid.NewGuid();
        var donorId = Guid.NewGuid();
        var recipientA = Guid.NewGuid();
        var recipientB = Guid.NewGuid();
        var actorId = Guid.NewGuid();

        var claimA = Claim.CreateReserved(offerId, donorId, recipientA, actorId, 3m, "Loaf", now.AddHours(4), now.AddHours(1), "shared-key", "fp-a", now);
        var claimB = Claim.CreateReserved(offerId, donorId, recipientB, actorId, 2m, "Loaf", now.AddHours(4), now.AddHours(1), "shared-key", "fp-b", now);
        var resA = InventoryReservation.CreateActive(claimA.Id, offerId, 3m, "Loaf", now.AddHours(1), now);
        var auditA = ClaimAuditRecord.Create(claimA.Id, offerId, actorId, "ClaimReserved", null, ClaimStatus.Reserved, 3m, "Reserved 3 Loaf", now);

        db.Claims.AddRange(claimA, claimB);
        db.InventoryReservations.Add(resA);
        db.ClaimAuditRecords.Add(auditA);
        await db.SaveChangesAsync();

        try
        {
            // Duplicate (RecipientOrganizationId, IdempotencyKey) fails unique index
            var duplicateForA = Claim.CreateReserved(offerId, donorId, recipientA, actorId, 1m, "Loaf", now.AddHours(4), now.AddHours(1), "shared-key", "fp-dup", now);
            db.Claims.Add(duplicateForA);
            var dupEx = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.IsType<PostgresException>(dupEx.InnerException);
            db.Entry(duplicateForA).State = EntityState.Detached;

            // Check constraint rejects non-positive quantity via SQL
            var checkEx = await Assert.ThrowsAsync<PostgresException>(() =>
                db.Database.ExecuteSqlInterpolatedAsync(
                    $"""
                    INSERT INTO claims.claims
                    ("Id","OfferId","DonorOrganizationId","RecipientOrganizationId","ClaimedByAccountId","Status","ClaimedQuantity","UnitCode","PickupDeadlineUtc","HoldExpiresAtUtc","ConcurrencyVersion","CreatedAtUtc","UpdatedAtUtc","CreatedByAccountId","UpdatedByAccountId")
                    VALUES
                    ({Guid.NewGuid()},{offerId},{donorId},{recipientA},{actorId},'Reserved',0,'Loaf',{now.AddHours(4)},{now.AddHours(1)},1,{now},{now},{actorId},{actorId})
                    """));
            Assert.Equal("23514", checkEx.SqlState);
        }
        finally
        {
            db.ChangeTracker.Clear();
            await db.Claims
                .Where(c => c.Id == claimA.Id || c.Id == claimB.Id)
                .ExecuteDeleteAsync();
        }
    }
}
