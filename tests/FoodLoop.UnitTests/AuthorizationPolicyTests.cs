using System.Net;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace FoodLoop.UnitTests;

public sealed class AuthorizationPolicyTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public AuthorizationPolicyTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
    }

    [Theory]
    [InlineData("/api/v1/auth/roles/donor")]
    [InlineData("/api/v1/auth/roles/recipient")]
    [InlineData("/api/v1/auth/roles/collector")]
    [InlineData("/api/v1/auth/roles/admin")]
    public async Task RoleEndpoints_ShouldReturn401WhenUnauthenticated(string path)
    {
        using var client = _factory.CreateClient();
        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AuthorizationOptions_ShouldConfigureFallbackPolicyAndAllPlatformRolePolicies()
    {
        using var scope = _factory.Services.CreateScope();
        var provider = scope.ServiceProvider.GetRequiredService<IAuthorizationPolicyProvider>();

        Assert.NotNull(await provider.GetFallbackPolicyAsync());
        Assert.NotNull(await provider.GetPolicyAsync(AuthorizationPolicies.RequireDonor));
        Assert.NotNull(await provider.GetPolicyAsync(AuthorizationPolicies.RequireRecipientOrganization));
        Assert.NotNull(await provider.GetPolicyAsync(AuthorizationPolicies.RequireCollector));
        Assert.NotNull(await provider.GetPolicyAsync(AuthorizationPolicies.RequireAdministrator));

        Assert.Equal(AuthorizationPolicies.RequireDonor, AuthorizationPolicies.ForRole(PlatformRole.Donor));
    }
}
