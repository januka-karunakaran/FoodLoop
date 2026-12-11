namespace FoodLoop.UnitTests;

public sealed class SecurityAndDocsTests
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
    public void ApiDockerfile_ShouldExistAndRunAsNonRootUser()
    {
        var dockerfilePath = Path.Combine(FindRepoRoot(), "src", "FoodLoop.Api", "Dockerfile");
        Assert.True(File.Exists(dockerfilePath), "src/FoodLoop.Api/Dockerfile must exist.");

        var content = File.ReadAllText(dockerfilePath);

        Assert.Contains("ContinuousIntegrationBuild=true", content, StringComparison.Ordinal);
        Assert.Contains("USER appuser", content, StringComparison.Ordinal);
        Assert.Contains("ENTRYPOINT", content, StringComparison.Ordinal);
    }

    [Fact]
    public void LocalDevelopmentRunbook_ShouldExistAndDocumentSyntheticDefaults()
    {
        var docPath = Path.Combine(FindRepoRoot(), "docs", "LOCAL_DEVELOPMENT.md");
        Assert.True(File.Exists(docPath), "docs/LOCAL_DEVELOPMENT.md must exist.");

        var content = File.ReadAllText(docPath);

        Assert.Contains("docker compose --env-file .env.example", content, StringComparison.Ordinal);
        Assert.Contains("dotnet ef database update", content, StringComparison.Ordinal);
        Assert.Contains("/health/ready", content, StringComparison.Ordinal);
    }

    [Fact]
    public void CiWorkflow_ShouldIncludeDeterministicBuildAndSecurityScans()
    {
        var workflowPath = Path.Combine(FindRepoRoot(), ".github", "workflows", "ci.yml");
        var yaml = File.ReadAllText(workflowPath);

        Assert.Contains("ContinuousIntegrationBuild=true", yaml, StringComparison.Ordinal);
        Assert.Contains("security-and-container-scan:", yaml, StringComparison.Ordinal);
        Assert.Contains("--vulnerable --include-transitive", yaml, StringComparison.Ordinal);
        Assert.Contains("trivy-action", yaml, StringComparison.Ordinal);
    }
}
