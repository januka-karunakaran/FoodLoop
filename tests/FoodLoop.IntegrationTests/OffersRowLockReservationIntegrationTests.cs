using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OffersRowLockReservationIntegrationTests(PostgresContainerFixture fixture)
{
    [Fact]
    public async Task ReservationStoreAndRepository_LockRow_CommitValidAllocations_AndRollbackOnFailure()
    {
        await using var factory = new FoodLoopApiFactory(fixture)
            .WithWebHostBuilder(builder => builder.UseEnvironment("Development"));

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<OffersDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<ClaimsDbContext>().Database.MigrateAsync();
        }

        var now = DateTimeOffset.UtcNow;
        var donorOrgId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var offer = FoodOffer.CreateDraft(donorOrgId, actorId, "RowLock Bread", "Fresh", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 10m, now);
        offer.SetPickupWindowAndLocation(now.AddMinutes(10), now.AddHours(4), now.AddHours(5), "10 St", "Colombo", "Colombo", 6.9271, 79.8612, now);
        offer.SetSafetyDetails(StorageCondition.Ambient, "Contains wheat", "Keep dry", null, now.AddHours(6), true, now);
        offer.Publish(now);

        using (var scope = factory.Services.CreateScope())
        {
            var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
            offersDb.FoodOffers.Add(offer);
            await offersDb.SaveChangesAsync();
        }

        try
        {
            using (var scope = factory.Services.CreateScope())
            {
                var store = scope.ServiceProvider.GetRequiredService<IOfferInventoryReservationStore>();

                // 1. Valid allocation of 4 Loaves -> PartiallyReserved, Remaining = 6
                var alloc1 = await store.AllocateWithRowLockAsync(offer.Id, 4m, "Loaf", actorId, now, CancellationToken.None);
                Assert.True(alloc1.IsSuccess);
                Assert.Equal(6m, alloc1.Value.RemainingAvailableQuantity);

                // 2. Insufficient inventory (7 > 6) -> fails and leaves ReservedQuantity untouched
                var overAlloc = await store.AllocateWithRowLockAsync(offer.Id, 7m, "Loaf", actorId, now, CancellationToken.None);
                Assert.True(overAlloc.IsFailure);
                Assert.Equal("claims.insufficient_inventory", overAlloc.Error.Code);

                // 3. Release 4 Loaves -> Published, Remaining = 10
                var rel = await store.ReleaseWithRowLockAsync(offer.Id, 4m, actorId, now, CancellationToken.None);
                Assert.True(rel.IsSuccess);
                Assert.Equal(10m, rel.Value.RemainingAvailableQuantity);
            }

            // 4. ClaimReservationRepository rolls back Claim, InventoryReservation, and ClaimAuditRecord on postInsertCheck failure
            using (var scope = factory.Services.CreateScope())
            {
                var repo = scope.ServiceProvider.GetRequiredService<IClaimReservationRepository>();
                var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();

                var claim = Claim.CreateReserved(offer.Id, donorOrgId, Guid.NewGuid(), actorId, 3m, "Loaf", now.AddHours(4), now.AddHours(1), null, null, now);
                var reservation = InventoryReservation.CreateActive(claim.Id, offer.Id, 3m, "Loaf", now.AddHours(1), now);
                var audit = ClaimAuditRecord.Create(claim.Id, offer.Id, actorId, "ClaimReserved", null, ClaimStatus.Reserved, 3m, "Test", now);
                var outbox = ClaimOutboxEvent.Create(claim.Id, offer.Id, "ClaimReserved", "{}", now);

                var rollbackResult = await repo.SaveNewClaimAtomicAsync(
                    claim,
                    reservation,
                    audit,
                    outbox,
                    () => Task.FromResult(Result.Failure(new Error("claims.simulated_rollback", "Simulated downstream failure."))),
                    CancellationToken.None);

                Assert.True(rollbackResult.IsFailure);
                Assert.False(await claimsDb.Claims.AnyAsync(c => c.Id == claim.Id));
                Assert.False(await claimsDb.InventoryReservations.AnyAsync(r => r.ClaimId == claim.Id));
                Assert.False(await claimsDb.ClaimAuditRecords.AnyAsync(a => a.ClaimId == claim.Id));
            }
        }
        finally
        {
            using var scope = factory.Services.CreateScope();
            var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
            await offersDb.FoodOffers.Where(o => o.Id == offer.Id).ExecuteDeleteAsync();
        }
    }
}
