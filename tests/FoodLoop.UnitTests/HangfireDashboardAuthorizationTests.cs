using System.Security.Claims;
using FoodLoop.Infrastructure.BackgroundJobs;
using Hangfire;
using Hangfire.Dashboard;
using Hangfire.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace FoodLoop.UnitTests;

public sealed class HangfireDashboardAuthorizationTests
{
    private sealed class StubStorage : JobStorage
    {
        public override IMonitoringApi GetMonitoringApi() => throw new NotSupportedException();
        public override IStorageConnection GetConnection() => throw new NotSupportedException();
    }

    private static DashboardContext CreateContext(ClaimsPrincipal user)
    {
        var httpContext = new DefaultHttpContext
        {
            User = user,
            RequestServices = new ServiceCollection().BuildServiceProvider()
        };
        return new AspNetCoreDashboardContext(new StubStorage(), new DashboardOptions(), httpContext);
    }

    [Fact]
    public void DashboardFilter_DeniesAnonymousAndNonAdmin_AllowsAdministratorOnly()
    {
        var filter = new HangfireAdminDashboardAuthorizationFilter();

        // 1. Anonymous user -> denied
        var anon = new ClaimsPrincipal(new ClaimsIdentity());
        Assert.False(filter.Authorize(CreateContext(anon)));

        // 2. Authenticated Donor -> denied
        var donor = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()), new Claim(ClaimTypes.Role, "Donor")],
            "Bearer"));
        Assert.False(filter.Authorize(CreateContext(donor)));

        // 3. Authenticated RecipientOrganization -> denied
        var recipient = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()), new Claim(ClaimTypes.Role, "RecipientOrganization")],
            "Bearer"));
        Assert.False(filter.Authorize(CreateContext(recipient)));

        // 4. Authenticated Administrator -> allowed
        var admin = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()), new Claim(ClaimTypes.Role, "Administrator")],
            "Bearer"));
        Assert.True(filter.Authorize(CreateContext(admin)));
    }
}
