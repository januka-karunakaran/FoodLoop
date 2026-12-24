using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.Modules.Organizations.Persistence;
using FoodLoop.Modules.Safety.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class ClaimsReservationExpiryIntegrationTests(PostgresContainerFixture fixture)
{
    private sealed class MutableTimeProvider(DateTimeOffset initialNow) : TimeProvider
    {
        public DateTimeOffset CurrentNow { get; set; } = initialNow;
        public override DateTimeOffset GetUtcNow() => CurrentNow;
    }

    [Fact]
    public async Task ReservationExpiryHandler_ExpiresEligbleClaimOnce_UnderRepeatedAndConcurrentExecution()
    {
        var baseNow = DateTimeOffset.UtcNow;
        var clock = new MutableTimeProvider(baseNow);

        await using var factory = new FoodLoopApiFactory(fixture)
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(clock);
                });
            });

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<OrganizationsDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<OffersDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<SafetyDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<ClaimsDbContext>().Database.MigrateAsync();
        }

        var offer = FoodOffer.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), "Expiring Loaves", "Fresh", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 10m, baseNow);
        offer.SetPickupWindowAndLocation(baseNow.AddMinutes(10), baseNow.AddHours(3), baseNow.AddHours(4), "10 St", "Colombo", "Colombo", 6.9271, 79.8612, baseNow);
        offer.SetSafetyDetails(StorageCondition.Ambient, "Contains wheat", "Keep dry", null, baseNow.AddHours(6), true, baseNow);
        offer.Publish(baseNow);
        offer.AllocateReservation(4m, baseNow);

        var claim = Claim.CreateReserved(
            offer.Id,
            offer.DonorOrganizationId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            4m,
            "Loaf",
            baseNow.AddHours(3),
            baseNow.AddMinutes(30),
            null,
            null,
            baseNow);
        var reservation = InventoryReservation.CreateActive(claim.Id, offer.Id, 4m, "Loaf", claim.HoldExpiresAtUtc, baseNow);

        using (var scope = factory.Services.CreateScope())
        {
            var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
            var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
            offersDb.FoodOffers.Add(offer);
            claimsDb.Claims.Add(claim);
            claimsDb.InventoryReservations.Add(reservation);
            await offersDb.SaveChangesAsync();
            await claimsDb.SaveChangesAsync();
        }

        try
        {
            // 1. Before hold expiry -> 0 expired
            using (var scope = factory.Services.CreateScope())
            {
                var svc = scope.ServiceProvider.GetRequiredService<IReservationExpiryService>();
                Assert.Equal(0, await svc.ProcessExpiredReservationsAsync(CancellationToken.None));
            }

            // 2. Advance clock past HoldExpiresAtUtc and run 4 concurrent workers simultaneously
            clock.CurrentNow = baseNow.AddMinutes(31);
            var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var tasks = Enumerable.Range(0, 4).Select(async _ =>
            {
                await startGate.Task;
                using var scope = factory.Services.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<IReservationExpiryService>();
                return await svc.ProcessExpiredReservationsAsync(CancellationToken.None);
            }).ToArray();

            startGate.SetResult();
            var counts = await Task.WhenAll(tasks);
            Assert.Equal(1, counts.Sum());

            // 3. Repeated sequential execution -> 0 expired
            using (var scope = factory.Services.CreateScope())
            {
                var svc = scope.ServiceProvider.GetRequiredService<IReservationExpiryService>();
                Assert.Equal(0, await svc.ProcessExpiredReservationsAsync(CancellationToken.None));
            }

            // 4. Verify database state: claim & reservation expired, offer reserved quantity restored to 0, 1 audit + 1 outbox
            using (var scope = factory.Services.CreateScope())
            {
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();

                var persistedOffer = await offersDb.FoodOffers.AsNoTracking().SingleAsync(o => o.Id == offer.Id);
                Assert.Equal(0m, persistedOffer.ReservedQuantity);
                Assert.Equal(10m, persistedOffer.AvailableQuantity);
                Assert.Equal(FoodOfferStatus.Published, persistedOffer.Status);

                var persistedClaim = await claimsDb.Claims.AsNoTracking().SingleAsync(c => c.Id == claim.Id);
                Assert.Equal(ClaimStatus.Expired, persistedClaim.Status);

                var persistedRes = await claimsDb.InventoryReservations.AsNoTracking().SingleAsync(r => r.ClaimId == claim.Id);
                Assert.Equal(ReservationStatus.Expired, persistedRes.Status);

                Assert.Equal(1, await claimsDb.ClaimAuditRecords.CountAsync(a => a.ClaimId == claim.Id && a.EventType == "ReservationExpired"));
                Assert.Equal(1, await claimsDb.ClaimOutboxEvents.CountAsync(e => e.ClaimId == claim.Id && e.EventType == "ReservationExpired"));
            }
        }
        finally
        {
            using var scope = factory.Services.CreateScope();
            var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
            var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
            await claimsDb.ClaimOutboxEvents.Where(e => e.ClaimId == claim.Id).ExecuteDeleteAsync();
            await claimsDb.ClaimAuditRecords.Where(a => a.ClaimId == claim.Id).ExecuteDeleteAsync();
            await claimsDb.InventoryReservations.Where(r => r.ClaimId == claim.Id).ExecuteDeleteAsync();
            await claimsDb.Claims.Where(c => c.Id == claim.Id).ExecuteDeleteAsync();
            await offersDb.FoodOffers.Where(o => o.Id == offer.Id).ExecuteDeleteAsync();
        }
    }
}
