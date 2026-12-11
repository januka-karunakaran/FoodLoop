using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Identity.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace FoodLoop.UnitTests;

public sealed class AuthAuditAndRateLimitTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public AuthAuditAndRateLimitTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("donor@foodloop.lk", "d***r@foodloop.lk")]
    [InlineData("ab@foodloop.lk", "a*@foodloop.lk")]
    [InlineData("a@foodloop.lk", "*@foodloop.lk")]
    public void AuthAuditEvent_MaskEmail_ShouldMaskLocalPart(string email, string expectedMasked)
    {
        var masked = AuthAuditEvent.MaskEmail(email);

        Assert.Equal(expectedMasked, masked);
        Assert.DoesNotContain(email, masked, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AuthEndpoints_ShouldEnforceStrictRateLimitingAndReturn429ProblemDetails()
    {
        var client = _factory
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.UseSetting("AuthRateLimit:PermitLimit", "2");
                builder.UseSetting("AuthRateLimit:WindowSeconds", "60");
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["AuthRateLimit:PermitLimit"] = "2",
                        ["AuthRateLimit:WindowSeconds"] = "60"
                    });
                });
            })
            .CreateClient();

        // First 2 requests are within permit limit (fail validation with 400, not 429)
        for (var i = 0; i < 2; i++)
        {
            var resp = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = "bad", password = "" });
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        }

        // 3rd request exceeds limit -> 429 Too Many Requests ProblemDetails
        var rateLimited = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = "bad", password = "" });
        Assert.Equal(HttpStatusCode.TooManyRequests, rateLimited.StatusCode);
        Assert.Equal("application/problem+json", rateLimited.Content.Headers.ContentType?.MediaType);

        var body = await rateLimited.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.TryGetProperty("traceId", out _));
    }
}
