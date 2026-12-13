using System.Net;
using System.Net.Http.Json;
using FoodLoop.Modules.Offers.Application;
using FoodLoop.Modules.Offers.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OffersReferenceDataIntegrationTests(PostgresContainerFixture fixture)
{
    [Fact]
    public async Task OffersDbContext_ShouldSeedReferenceDataAndServeReferenceDataEndpoint()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using (var scope = factory.Services.CreateScope())
        {
            var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
            await offersDb.Database.MigrateAsync();
        }

        using var client = factory.CreateClient();
        var response = await client.GetAsync("/api/v1/offers/reference-data");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var data = await response.Content.ReadFromJsonAsync<OffersReferenceDataResponse>();
        Assert.NotNull(data);
        Assert.Equal(6, data.Categories.Count);
        Assert.Equal(8, data.Units.Count);
        Assert.Contains(data.Categories, c => c.Code == "PREPARED_MEALS" && c.RequiresColdChainByDefault);
        Assert.Contains(data.Units, u => u.Code == "KG" && u.Symbol == "kg");
    }
}
