using System.Net;
using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.Modules.Offers.Application;
using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class ReportingImpactSummaryIntegrationTests(PostgresContainerFixture fixture)
{
    [Fact]
    public async Task OfferAndClaimImpactReadSources_EnforceHalfOpenUtcBoundaries()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using var scope = factory.Services.CreateScope();
        var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
        var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();

        await offersDb.Database.MigrateAsync();
        await claimsDb.Database.MigrateAsync();

        var donorId = Guid.NewGuid();
        var recipientId = Guid.NewGuid();
        var actorId = Guid.NewGuid();

        var windowStartUtc = new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero);
        var windowEndUtc = new DateTimeOffset(2026, 12, 28, 0, 0, 0, TimeSpan.Zero);

        // Exactly at fromUtc -> included
        var atStart = FoodOffer.CreateDraft(donorId, actorId, "At Start", "Included", FoodCategory.BakeryAndPastry, MeasurementUnit.Kilogram, 10m, windowStartUtc);
        atStart.Publish(windowStartUtc);

        // Exactly at toUtc -> excluded (half-open [fromUtc, toUtc))
        var atEnd = FoodOffer.CreateDraft(donorId, actorId, "At End", "Excluded", FoodCategory.BakeryAndPastry, MeasurementUnit.Kilogram, 20m, windowEndUtc);
        atEnd.Publish(windowEndUtc);

        offersDb.FoodOffers.AddRange(atStart, atEnd);
        await offersDb.SaveChangesAsync();

        var claimIncluded = Claim.CreateReserved(atStart.Id, donorId, recipientId, actorId, 5m, "Kilogram", windowStartUtc.AddHours(4), windowStartUtc.AddHours(1), null, null, windowStartUtc);
        var claimExcluded = Claim.CreateReserved(atEnd.Id, donorId, recipientId, actorId, 5m, "Kilogram", windowEndUtc.AddHours(4), windowEndUtc.AddHours(1), null, null, windowEndUtc);

        claimsDb.Claims.AddRange(claimIncluded, claimExcluded);
        await claimsDb.SaveChangesAsync();

        var offerSource = new OfferImpactReadSource(offersDb);
        var claimSource = new ClaimImpactReadSource(claimsDb);

        // Pass +05:30 offset equivalent to [2026-12-27T00:00:00Z, 2026-12-28T00:00:00Z)
        var startOffset = new DateTimeOffset(2026, 12, 27, 5, 30, 0, TimeSpan.FromMinutes(330));
        var endOffset = new DateTimeOffset(2026, 12, 28, 5, 30, 0, TimeSpan.FromMinutes(330));

        var offerCounts = await offerSource.GetOfferImpactCountsAsync(donorId, startOffset, endOffset, CancellationToken.None);
        var claimCounts = await claimSource.GetClaimImpactCountsAsync(donorId, recipientId, startOffset, endOffset, CancellationToken.None);

        Assert.Equal(1, offerCounts.TotalOffersPublished);
        Assert.Equal(1, claimCounts.TotalClaimsCreated);
    }

    [Fact]
    public async Task ImpactSummaryEndpoints_RequireAuthentication()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using var client = factory.CreateClient();

        var orgId = Guid.NewGuid();
        var donorResp = await client.GetAsync($"/api/v1/reports/organizations/{orgId}/donor-impact");
        var recipientResp = await client.GetAsync($"/api/v1/reports/organizations/{orgId}/recipient-impact");
        var adminResp = await client.GetAsync("/api/v1/reports/admin/impact-summary");

        Assert.Equal(HttpStatusCode.Unauthorized, donorResp.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, recipientResp.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, adminResp.StatusCode);
    }
}
