using System.Net;
using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class ReportingTimelinessMetricsIntegrationTests(PostgresContainerFixture fixture)
{
    [Fact]
    public async Task ClaimImpactReadSource_ComputesCollectionBeforeDeadline_AndEmptyRate()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using var scope = factory.Services.CreateScope();
        var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();

        await claimsDb.Database.MigrateAsync();

        var emptyDonor = Guid.NewGuid();
        var readSource = new ClaimImpactReadSource(claimsDb);

        var emptyMetrics = await readSource.GetCollectionDeadlineMetricsAsync(emptyDonor, null, null, CancellationToken.None);
        Assert.Equal(0, emptyMetrics.CollectedCount);
        Assert.Null(emptyMetrics.CollectionBeforeDeadlineRate);

        var donorId = Guid.NewGuid();
        var recipientId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var onTime = Claim.CreateReserved(Guid.NewGuid(), donorId, recipientId, actorId, 5m, "Kilogram", now.AddHours(2), now.AddHours(1), null, null, now);
        var res1 = InventoryReservation.CreateActive(onTime.Id, onTime.OfferId, 5m, "Kilogram", now.AddHours(1), now);
        Assert.True(onTime.MarkCollected(res1, actorId, now.AddMinutes(30)).IsSuccess); // before deadline

        var late = Claim.CreateReserved(Guid.NewGuid(), donorId, recipientId, actorId, 5m, "Kilogram", now.AddHours(2), now.AddHours(1), null, null, now);
        var res2 = InventoryReservation.CreateActive(late.Id, late.OfferId, 5m, "Kilogram", now.AddHours(1), now);
        Assert.True(late.MarkCollected(res2, actorId, now.AddHours(3)).IsSuccess); // after deadline

        claimsDb.Claims.AddRange(onTime, late);
        await claimsDb.SaveChangesAsync();

        var metrics = await readSource.GetCollectionDeadlineMetricsAsync(donorId, null, null, CancellationToken.None);
        Assert.Equal(2, metrics.CollectedCount);
        Assert.Equal(1, metrics.CollectedOnTimeCount);
        Assert.Equal(1, metrics.CollectedLateCount);
        Assert.Equal(0.5m, metrics.CollectionBeforeDeadlineRate);
    }

    [Fact]
    public async Task TimelinessEndpoints_RequireAuthentication()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using var client = factory.CreateClient();

        var donorResp = await client.GetAsync($"/api/v1/reports/organizations/{Guid.NewGuid()}/donor-timeliness");
        var adminResp = await client.GetAsync("/api/v1/reports/admin/timeliness-metrics");

        Assert.Equal(HttpStatusCode.Unauthorized, donorResp.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, adminResp.StatusCode);
    }
}
