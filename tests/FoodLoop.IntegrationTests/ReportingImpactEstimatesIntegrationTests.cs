using System.Net;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class ReportingImpactEstimatesIntegrationTests(PostgresContainerFixture fixture)
{
    [Fact]
    public async Task ImpactEstimateEndpoints_RequireAuthentication()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using var client = factory.CreateClient();

        var orgId = Guid.NewGuid();
        var donorResp = await client.GetAsync($"/api/v1/reports/organizations/{orgId}/donor-impact/estimates");
        var recipientResp = await client.GetAsync($"/api/v1/reports/organizations/{orgId}/recipient-impact/estimates");
        var adminResp = await client.GetAsync("/api/v1/reports/admin/impact-summary/estimates");

        Assert.Equal(HttpStatusCode.Unauthorized, donorResp.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, recipientResp.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, adminResp.StatusCode);
    }
}
