using System.Net;
using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class ReportingDonationHistoryIntegrationTests(PostgresContainerFixture fixture)
{
    [Fact]
    public async Task ClaimDonationHistoryReadSource_PaginatesAndIsolatesByOrganization()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using var scope = factory.Services.CreateScope();
        var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();

        await claimsDb.Database.MigrateAsync();

        var donorA = Guid.NewGuid();
        var donorB = Guid.NewGuid();
        var recipientA = Guid.NewGuid();
        var recipientB = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var baseTime = DateTimeOffset.UtcNow.AddHours(-5);

        var c1 = Claim.CreateReserved(Guid.NewGuid(), donorA, recipientA, actorId, 5m, "KG", baseTime.AddHours(6), baseTime.AddHours(2), null, null, baseTime);
        var c2 = Claim.CreateReserved(Guid.NewGuid(), donorA, recipientB, actorId, 10m, "KG", baseTime.AddHours(6), baseTime.AddHours(2), null, null, baseTime.AddMinutes(10));
        var c3 = Claim.CreateReserved(Guid.NewGuid(), donorA, recipientA, actorId, 15m, "KG", baseTime.AddHours(6), baseTime.AddHours(2), null, null, baseTime.AddMinutes(20));
        var c4 = Claim.CreateReserved(Guid.NewGuid(), donorB, recipientB, actorId, 20m, "KG", baseTime.AddHours(6), baseTime.AddHours(2), null, null, baseTime.AddMinutes(30));

        claimsDb.Claims.AddRange(c1, c2, c3, c4);
        await claimsDb.SaveChangesAsync();

        var readSource = new ClaimDonationHistoryReadSource(claimsDb);

        var donorPage1 = await readSource.GetDonorHistoryAsync(donorA, 1, 2, CancellationToken.None);
        var donorPage2 = await readSource.GetDonorHistoryAsync(donorA, 2, 2, CancellationToken.None);
        var recipientAHistory = await readSource.GetRecipientHistoryAsync(recipientA, 1, 10, CancellationToken.None);

        Assert.Equal(3, donorPage1.TotalCount);
        Assert.Equal(2, donorPage1.Items.Count);
        Assert.Equal(c3.Id, donorPage1.Items[0].ClaimId);
        Assert.Equal(c2.Id, donorPage1.Items[1].ClaimId);

        Assert.Single(donorPage2.Items);
        Assert.Equal(c1.Id, donorPage2.Items[0].ClaimId);

        Assert.Equal(2, recipientAHistory.TotalCount);
        Assert.All(recipientAHistory.Items, item => Assert.Equal(recipientA, item.RecipientOrganizationId));
    }

    [Fact]
    public async Task ReportingEndpoints_RequireAuthentication()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using var client = factory.CreateClient();

        var orgId = Guid.NewGuid();
        var donorResp = await client.GetAsync($"/api/v1/reports/organizations/{orgId}/donor-history");
        var recipientResp = await client.GetAsync($"/api/v1/reports/organizations/{orgId}/recipient-history");

        Assert.Equal(HttpStatusCode.Unauthorized, donorResp.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, recipientResp.StatusCode);
    }
}
