using System.Net;
using FoodLoop.Modules.Offers.Application;
using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class ReportingQuantityMetricsIntegrationTests(PostgresContainerFixture fixture)
{
    [Fact]
    public async Task OfferQuantityMetricsReadSource_AggregatesByUnitWithoutDoubleCounting()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using var scope = factory.Services.CreateScope();
        var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();

        await offersDb.Database.MigrateAsync();

        var donorId = Guid.NewGuid();
        var otherDonorId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var draftOffer = FoodOffer.CreateDraft(donorId, actorId, "Draft Bread", "Draft item", FoodCategory.BakeryAndPastry, MeasurementUnit.Kilogram, 99m, now);
        var activeOffer = FoodOffer.CreateDraft(donorId, actorId, "Active Bread", "Published item", FoodCategory.BakeryAndPastry, MeasurementUnit.Kilogram, 50m, now);
        activeOffer.Publish(now);
        activeOffer.AllocateReservation(20m, now.AddMinutes(1));
        activeOffer.MarkCollected(15m, now.AddMinutes(2));

        var otherOffer = FoodOffer.CreateDraft(otherDonorId, actorId, "Other Org", "Other item", FoodCategory.FreshProduce, MeasurementUnit.Kilogram, 75m, now);
        otherOffer.Publish(now);

        offersDb.FoodOffers.AddRange(draftOffer, activeOffer, otherOffer);
        await offersDb.SaveChangesAsync();

        var readSource = new OfferQuantityMetricsReadSource(offersDb);
        var donorMetrics = await readSource.GetQuantityMetricsAsync(donorId, now.AddMinutes(-5), now.AddMinutes(5), CancellationToken.None);

        var kg = Assert.Single(donorMetrics);
        Assert.Equal(nameof(MeasurementUnit.Kilogram), kg.Unit);
        Assert.Equal(50m, kg.OfferedQuantity);
        Assert.Equal(30m, kg.AvailableQuantity);
        Assert.Equal(5m, kg.ReservedQuantity);
        Assert.Equal(15m, kg.CollectedQuantity);
    }

    [Fact]
    public async Task QuantityMetricsEndpoints_RequireAuthentication()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using var client = factory.CreateClient();

        var donorResp = await client.GetAsync($"/api/v1/reports/organizations/{Guid.NewGuid()}/quantity-metrics");
        var adminResp = await client.GetAsync("/api/v1/reports/admin/quantity-metrics");

        Assert.Equal(HttpStatusCode.Unauthorized, donorResp.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, adminResp.StatusCode);
    }
}
