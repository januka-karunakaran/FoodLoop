namespace FoodLoop.UnitTests;

public sealed class DiscoveryPerformanceDocTests
{
    [Fact]
    public void PilotSpatialBenchmarkDoc_ExistsAndDefinesScenarioAndP95Target()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var docPath = Path.Combine(root, "docs", "discovery", "pilot-spatial-performance-benchmark.md");

        Assert.True(File.Exists(docPath), $"Expected doc at {docPath}");
        var content = File.ReadAllText(docPath);
        Assert.Contains("ix_food_offers_pickup_location_gist", content, StringComparison.Ordinal);
        Assert.Contains("p95", content, StringComparison.OrdinalIgnoreCase);
    }
}
