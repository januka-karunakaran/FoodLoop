namespace FoodLoop.UnitTests;

public sealed class DockerComposeTests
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
    public void DockerComposeAndEnvExample_ShouldDefineRequiredLocalServicesAndHealthchecks()
    {
        var root = FindRepoRoot();
        var composePath = Path.Combine(root, "docker-compose.yml");
        var envExamplePath = Path.Combine(root, ".env.example");

        Assert.True(File.Exists(composePath), "docker-compose.yml must exist at repository root.");
        Assert.True(File.Exists(envExamplePath), ".env.example must exist at repository root.");

        var compose = File.ReadAllText(composePath);

        Assert.Contains("postgis/postgis:", compose, StringComparison.Ordinal);
        Assert.Contains("redis:", compose, StringComparison.Ordinal);
        Assert.Contains("minio/minio:", compose, StringComparison.Ordinal);
        Assert.Contains("axllent/mailpit:", compose, StringComparison.Ordinal);
        Assert.Contains("healthcheck:", compose, StringComparison.Ordinal);
        Assert.Contains("pg_isready", compose, StringComparison.Ordinal);
        Assert.Contains("redis-cli", compose, StringComparison.Ordinal);
    }
}
