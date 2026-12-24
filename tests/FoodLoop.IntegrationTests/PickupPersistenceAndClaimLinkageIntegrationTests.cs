using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.Modules.Organizations.Persistence;
using FoodLoop.Modules.Pickup.Application;
using FoodLoop.Modules.Pickup.Domain;
using FoodLoop.Modules.Pickup.Persistence;
using FoodLoop.Modules.Safety.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class PickupPersistenceAndClaimLinkageIntegrationTests(PostgresContainerFixture fixture)
{
    private sealed class AllowRecipientGuard : IRecipientOrganizationGuard
    {
        public Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(
            Guid recipientOrganizationId,
            Guid actorAccountId,
            CancellationToken cancellationToken)
            => Task.FromResult(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed));
    }

    [Fact]
    public async Task PickupPersistence_EnforcesAcceptedClaimLinkage_UniqueClaimId_AndAppendOnlyAudit()
    {
        await using var factory = new FoodLoopApiFactory(fixture)
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IRecipientOrganizationGuard>();
                    services.AddScoped<IRecipientOrganizationGuard, AllowRecipientGuard>();
                });
            });

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<OrganizationsDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<OffersDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<SafetyDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<ClaimsDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<PickupDbContext>().Database.MigrateAsync();
        }

        var now = DateTimeOffset.UtcNow;
        var claim = Claim.CreateReserved(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            5m,
            "Loaf",
            now.AddHours(3),
            now.AddHours(1),
            null,
            null,
            now);
        var reservation = InventoryReservation.CreateActive(claim.Id, claim.OfferId, 5m, "Loaf", now.AddHours(1), now);

        using (var scope = factory.Services.CreateScope())
        {
            var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
            claimsDb.Claims.Add(claim);
            claimsDb.InventoryReservations.Add(reservation);
            await claimsDb.SaveChangesAsync();
        }

        try
        {
            // 1. Reserved (not yet Accepted) claim -> rejected with pickup.claim_not_accepted
            using (var scope = factory.Services.CreateScope())
            {
                var pickupSvc = scope.ServiceProvider.GetRequiredService<IPickupService>();
                var denied = await pickupSvc.InitializePickupAsync(
                    Guid.NewGuid(),
                    new InitializePickupRequest(claim.Id),
                    CancellationToken.None);
                Assert.True(denied.IsFailure);
                Assert.Equal("pickup.claim_not_accepted", denied.Error.Code);
            }

            // 2. Accept the claim, then initialize pickup -> persisted atomically with audit
            using (var scope = factory.Services.CreateScope())
            {
                var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
                var trackedClaim = await claimsDb.Claims.SingleAsync(c => c.Id == claim.Id);
                var trackedRes = await claimsDb.InventoryReservations.SingleAsync(r => r.ClaimId == claim.Id);
                Assert.True(trackedClaim.Accept(trackedRes, Guid.NewGuid(), now).IsSuccess);
                await claimsDb.SaveChangesAsync();
            }

            Guid pickupId;
            using (var scope = factory.Services.CreateScope())
            {
                var pickupSvc = scope.ServiceProvider.GetRequiredService<IPickupService>();
                var created = await pickupSvc.InitializePickupAsync(
                    Guid.NewGuid(),
                    new InitializePickupRequest(claim.Id),
                    CancellationToken.None);
                Assert.True(created.IsSuccess);
                Assert.Equal(PickupStatus.Scheduled, created.Value.Status);
                pickupId = created.Value.Id;

                // Duplicate initialization -> pickup.already_exists
                var duplicate = await pickupSvc.InitializePickupAsync(
                    Guid.NewGuid(),
                    new InitializePickupRequest(claim.Id),
                    CancellationToken.None);
                Assert.True(duplicate.IsFailure);
                Assert.Equal("pickup.already_exists", duplicate.Error.Code);
            }

            // 3. Audit record exists and is append-only
            using (var scope = factory.Services.CreateScope())
            {
                var pickupDb = scope.ServiceProvider.GetRequiredService<PickupDbContext>();
                var audit = await pickupDb.PickupAuditRecords.SingleAsync(a => a.PickupId == pickupId);
                Assert.Equal("PickupScheduled", audit.EventType);

                pickupDb.PickupAuditRecords.Remove(audit);
                await Assert.ThrowsAsync<InvalidOperationException>(() => pickupDb.SaveChangesAsync());
                pickupDb.ChangeTracker.Clear();
            }
        }
        finally
        {
            using var scope = factory.Services.CreateScope();
            var pickupDb = scope.ServiceProvider.GetRequiredService<PickupDbContext>();
            var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
            await pickupDb.PickupAuditRecords.Where(a => a.ClaimId == claim.Id).ExecuteDeleteAsync();
            await pickupDb.Pickups.Where(p => p.ClaimId == claim.Id).ExecuteDeleteAsync();
            await claimsDb.InventoryReservations.Where(r => r.ClaimId == claim.Id).ExecuteDeleteAsync();
            await claimsDb.Claims.Where(c => c.Id == claim.Id).ExecuteDeleteAsync();
        }
    }
}
