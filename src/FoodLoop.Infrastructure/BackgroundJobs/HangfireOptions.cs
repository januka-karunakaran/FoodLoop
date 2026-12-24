namespace FoodLoop.Infrastructure.BackgroundJobs;

public sealed class HangfireOptions
{
    public const string SectionName = "Hangfire";

    public bool Enabled { get; set; }

    public bool EnableServer { get; set; } = true;

    public bool EnableDashboard { get; set; } = true;

    public string DashboardPath { get; set; } = "/hangfire";

    public string SchemaName { get; set; } = "hangfire";

    public int WorkerCount { get; set; } = 4;
}
