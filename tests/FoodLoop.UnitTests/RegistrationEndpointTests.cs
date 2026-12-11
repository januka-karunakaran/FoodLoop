using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Identity.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FoodLoop.UnitTests;

public sealed class RegistrationEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public RegistrationEndpointTests(WebApplicationFactory<Program> factory)
    {
        _client = factory
            .WithWebHostBuilder(builder => builder.UseEnvironment("Development"))
            .CreateClient();
    }

    [Theory]
    [InlineData("not-an-email", "Colombo Bakery", "StrongPass!2026", PlatformRole.Donor)]
    [InlineData("donor@foodloop.lk", "", "StrongPass!2026", PlatformRole.Donor)]
    [InlineData("donor@foodloop.lk", "Colombo Bakery", "weak", PlatformRole.Donor)]
    [InlineData("admin@foodloop.lk", "Admin User", "StrongPass!2026", PlatformRole.Administrator)]
    public async Task Register_ShouldReturn400ValidationProblemForMalformedOrDisallowedInput(
        string email,
        string fullName,
        string password,
        PlatformRole role)
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            fullName,
            password,
            role
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.TryGetProperty("errors", out _));
    }
}
