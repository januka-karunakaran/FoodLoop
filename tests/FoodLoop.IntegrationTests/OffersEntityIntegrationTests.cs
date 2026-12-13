using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OffersEntityIntegrationTests(PostgresContainerFixture fixture)
{
    [Fact]
    public async Task FoodOffers_ShouldPersistExactDecimalPrecision_AndEnforcePostgresCheckConstraints()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using var scope = factory.Services.CreateScope();
        var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();

        await offersDb.Database.MigrateAsync();

        var now = DateTimeOffset.UtcNow;
        var offer = FoodOffer.CreateDraft(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Evening Pastries",
            "Assorted baked goods",
            FoodCategory.BakeryAndPastry,
            MeasurementUnit.Kilogram,
            15.625m,
            now);

        offer.AllocateReservation(5.125m, now.AddMinutes(1));
        offer.MarkCollected(2.000m, now.AddMinutes(2));

        offersDb.FoodOffers.Add(offer);
        await offersDb.SaveChangesAsync();
        offersDb.ChangeTracker.Clear();

        var reloaded = await offersDb.FoodOffers.AsNoTracking().SingleAsync(o => o.Id == offer.Id);
        Assert.Equal(15.625m, reloaded.TotalQuantity);
        Assert.Equal(3.125m, reloaded.ReservedQuantity);
        Assert.Equal(2.000m, reloaded.CollectedQuantity);
        Assert.Equal(10.500m, reloaded.AvailableQuantity);

        // PostgreSQL CHECK constraint must reject overallocation even via direct SQL
        await Assert.ThrowsAnyAsync<Exception>(() =>
            offersDb.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE offers.food_offers SET \"ReservedQuantity\" = 20.000 WHERE \"Id\" = {offer.Id}"));

        // PostgreSQL CHECK constraint must reject nonpositive TotalQuantity even via direct SQL
        await Assert.ThrowsAnyAsync<Exception>(() =>
            offersDb.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE offers.food_offers SET \"TotalQuantity\" = 0.000 WHERE \"Id\" = {offer.Id}"));
    }
}
