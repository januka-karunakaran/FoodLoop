using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FoodLoop.UnitTests;

public sealed class ApiConventionsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public ApiConventionsTests(WebApplicationFactory<Program> factory)
    {
        _client = factory
            .WithWebHostBuilder(builder => builder.UseEnvironment("Development"))
            .CreateClient();
    }

    [Fact]
    public async Task VersionedSystemInfo_ShouldReturn200WithApiSupportedVersionsHeader()
    {
        var response = await _client.GetAsync("/api/v1/system/info");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("api-supported-versions", out var versions));
        Assert.Contains("1.0", versions);
    }

    [Fact]
    public async Task UnsupportedApiVersionHeader_ShouldReturn400ProblemDetails()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/system/info");
        request.Headers.Add("X-Api-Version", "99.0");

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task UnknownRoute_ShouldReturn404ProblemDetails()
    {
        var response = await _client.GetAsync("/api/v1/system/nonexistent-endpoint");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task InvalidRequestPayload_ShouldReturn400ValidationProblemDetails()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/system/validate-contract", new { name = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.TryGetProperty("errors", out var errors));
        Assert.True(errors.TryGetProperty("Name", out _));
        Assert.True(body.TryGetProperty("traceId", out _));
    }

    [Fact]
    public async Task ValidRequestPayload_ShouldReturn200()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/system/validate-contract", new { name = "FoodLoop" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
