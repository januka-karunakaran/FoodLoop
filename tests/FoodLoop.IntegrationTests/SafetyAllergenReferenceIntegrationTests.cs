using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class SafetyAllergenReferenceIntegrationTests(PostgresContainerFixture fixture)
{
    [Fact]
    public async Task SafetyAllergensEndpoint_ShouldReturnCatalogAndNonInferenceNotice()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/safety/allergens");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(14, json.GetProperty("allergens").GetArrayLength());
        Assert.Equal(4, json.GetProperty("disclosureStatuses").GetArrayLength());
        Assert.Contains(
            "never imply allergen-free",
            json.GetProperty("nonInferenceNotice").GetString()!,
            StringComparison.OrdinalIgnoreCase);
    }
}
