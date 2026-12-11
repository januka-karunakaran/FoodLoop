namespace FoodLoop.UnitTests;

public sealed class CiWorkflowTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "FoodLoop.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate FoodLoop repository root.");
    }

    [Fact]
    public void CiWorkflow_ShouldRequirePullRequestTriggersServicesAndNonemptyTestEvidence()
    {
        var workflowPath = Path.Combine(FindRepoRoot(), ".github", "workflows", "ci.yml");
        Assert.True(File.Exists(workflowPath), ".github/workflows/ci.yml must exist.");

        var yaml = File.ReadAllText(workflowPath);

        Assert.Contains("pull_request:", yaml, StringComparison.Ordinal);
        Assert.Contains("integration-services-smoke:", yaml, StringComparison.Ordinal);
        Assert.Contains("postgis/postgis:", yaml, StringComparison.Ordinal);
        Assert.Contains("redis:", yaml, StringComparison.Ordinal);
        Assert.Contains("unit-tests.trx", yaml, StringComparison.Ordinal);
        Assert.Contains("integration-tests.trx", yaml, StringComparison.Ordinal);
        Assert.Contains("Enforce nonempty test evidence", yaml, StringComparison.Ordinal);
    }
}
