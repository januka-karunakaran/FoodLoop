using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite.Geometries;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OffersPostGisIntegrationTests(PostgresContainerFixture fixture)
{
    [Fact]
    public async Task OffersDbContext_SpatialIndexExists_AndPostGisDistanceQueryFiltersByMeters()
    {
        await using var factory = new FoodLoopApiFactory(fixture)
            .WithWebHostBuilder(builder => builder.UseEnvironment("Development"));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
        await db.Database.MigrateAsync();

        // Verify GIST spatial index exists in pg_indexes
        var indexExists = await db.Database
            .SqlQueryRaw<int>(
                """
                SELECT COUNT(*)::int AS "Value"
                FROM pg_indexes
                WHERE schemaname = 'offers'
                  AND tablename = 'food_offers'
                  AND indexname = 'ix_food_offers_pickup_location_gist'
                """)
            .SingleAsync();
        Assert.Equal(1, indexExists);

        var now = DateTimeOffset.UtcNow;
        var donorOrgId = Guid.NewGuid();
        var actorId = Guid.NewGuid();

        var nearOffer = FoodOffer.CreateDraft(donorOrgId, actorId, "Near Colombo", "Near", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 5m, now);
        nearOffer.SetPickupWindowAndLocation(now.AddHours(1), now.AddHours(3), now.AddHours(4), "1 Pettah Rd", "Colombo", "Colombo", 6.9355, 79.8500, now);

        var farOffer = FoodOffer.CreateDraft(donorOrgId, actorId, "Far Kandy", "Far", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 5m, now);
        farOffer.SetPickupWindowAndLocation(now.AddHours(1), now.AddHours(3), now.AddHours(4), "1 Peradeniya Rd", "Kandy", "Kandy", 7.2906, 80.6337, now);

        db.FoodOffers.AddRange(nearOffer, farOffer);
        await db.SaveChangesAsync();

        try
        {
            var colomboCenter = new Point(79.8612, 6.9271) { SRID = 4326 };
            var nearbyIds = await db.FoodOffers
                .AsNoTracking()
                .Where(o => o.Id == nearOffer.Id || o.Id == farOffer.Id)
                .Where(o => o.PickupLocation != null && o.PickupLocation.IsWithinDistance(colomboCenter, 5000))
                .Select(o => o.Id)
                .ToListAsync();

            var singleId = Assert.Single(nearbyIds);
            Assert.Equal(nearOffer.Id, singleId);

            var distanceMeters = await db.FoodOffers
                .AsNoTracking()
                .Where(o => o.Id == nearOffer.Id)
                .Select(o => o.PickupLocation!.Distance(colomboCenter))
                .SingleAsync();

            Assert.InRange(distanceMeters, 1000, 2500);
        }
        finally
        {
            db.FoodOffers.RemoveRange(nearOffer, farOffer);
            await db.SaveChangesAsync();
        }
    }
}
