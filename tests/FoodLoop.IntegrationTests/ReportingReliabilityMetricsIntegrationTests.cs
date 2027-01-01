using System.Net;
using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.Modules.Moderation.Application;
using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.Modules.Moderation.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class ReportingReliabilityMetricsIntegrationTests(PostgresContainerFixture fixture)
{
    [Fact]
    public async Task ClaimAndModerationReadSources_ComputeRatesWithDocumentedDenominators()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using var scope = factory.Services.CreateScope();
        var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
        var moderationDb = scope.ServiceProvider.GetRequiredService<ModerationDbContext>();

        await claimsDb.Database.MigrateAsync();
        await moderationDb.Database.MigrateAsync();

        var donorId = Guid.NewGuid();
        var recipientId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var c1 = Claim.CreateReserved(Guid.NewGuid(), donorId, recipientId, actorId, 5m, "Kilogram", now.AddHours(2), now.AddHours(1), null, null, now);
        var res1 = InventoryReservation.CreateActive(c1.Id, c1.OfferId, 5m, "Kilogram", now.AddHours(1), now);
        Assert.True(c1.Cancel(res1, false, "Recipient cancelled", actorId, now.AddMinutes(5)).IsSuccess);

        var c2 = Claim.CreateReserved(Guid.NewGuid(), donorId, recipientId, actorId, 5m, "Kilogram", now.AddHours(2), now.AddHours(1), null, null, now);
        var res2 = InventoryReservation.CreateActive(c2.Id, c2.OfferId, 5m, "Kilogram", now.AddHours(1), now);
        Assert.True(c2.MarkExpired(res2, actorId, now.AddHours(2)).IsSuccess);

        claimsDb.Claims.AddRange(c1, c2);
        await claimsDb.SaveChangesAsync();

        var issue1Result = IssueReport.Create(actorId, recipientId, IssueTargetKind.Organization, null, null, null, donorId, IssueType.SuspiciousActivity, "Suspicious activity observed at donor organization", now);
        Assert.True(issue1Result.IsSuccess);
        var issue1 = issue1Result.Value;
        Assert.True(issue1.TransitionTo(IssueStatus.Resolved, "Resolved", actorId, now.AddHours(2)).IsSuccess);
        var issue2Result = IssueReport.Create(actorId, recipientId, IssueTargetKind.Organization, null, null, null, donorId, IssueType.UnsafeFood, "Food temperature appeared unsafe at handover", now);
        Assert.True(issue2Result.IsSuccess);
        var issue2 = issue2Result.Value;

        moderationDb.IssueReports.AddRange(issue1, issue2);
        await moderationDb.SaveChangesAsync();

        var claimSource = new ClaimImpactReadSource(claimsDb);
        var modSource = new ModerationMetricsReadSource(moderationDb);

        var rel = await claimSource.GetCancellationAndNoShowMetricsAsync(donorId, null, null, CancellationToken.None);
        Assert.Equal(2, rel.TotalClaims);
        Assert.Equal(1, rel.CancelledByRecipientCount);
        Assert.Equal(1, rel.ExpiredNoShowCount);
        Assert.Equal(0.5m, rel.CancellationRate);
        Assert.Equal(0.5m, rel.NoShowRate);
        Assert.Equal("TotalClaimsCreatedInWindow", rel.CancellationDenominator);

        var safety = await modSource.GetSafetyReportResolutionMetricsAsync(donorId, null, null, CancellationToken.None);
        Assert.Equal(2, safety.TotalIssuesReported);
        Assert.Equal(1, safety.ResolvedIssuesCount);
        Assert.Equal(1, safety.OpenOrInProgressIssuesCount);
        Assert.Equal(0.5m, safety.ResolutionRate);
        Assert.Equal(2d, safety.AverageResolutionHours);
        Assert.Equal("TotalIssuesReportedInWindow", safety.ResolutionDenominator);
    }

    [Fact]
    public async Task ReliabilityEndpoints_RequireAuthentication()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using var client = factory.CreateClient();

        var donorResp = await client.GetAsync($"/api/v1/reports/organizations/{Guid.NewGuid()}/donor-reliability");
        var adminResp = await client.GetAsync("/api/v1/reports/admin/reliability-metrics");

        Assert.Equal(HttpStatusCode.Unauthorized, donorResp.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, adminResp.StatusCode);
    }
}
