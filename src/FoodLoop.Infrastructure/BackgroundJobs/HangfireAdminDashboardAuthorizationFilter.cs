using Hangfire.Dashboard;

namespace FoodLoop.Infrastructure.BackgroundJobs;

/// <summary>
/// Restricts Hangfire dashboard access strictly to authenticated Administrator accounts.
/// </summary>
public sealed class HangfireAdminDashboardAuthorizationFilter : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        var httpContext = context.GetHttpContext();
        return httpContext.User.Identity?.IsAuthenticated == true
            && httpContext.User.IsInRole("Administrator");
    }
}
