using FoodLoop.Modules.Discovery.Application;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class OfferDiscoveryRankerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private static OfferDiscoveryCandidate Candidate(
        Guid id,
        double distanceMeters,
        double expiresInHours,
        decimal quantity,
        double windowMinutes = 120)
        => new(
            id,
            Guid.NewGuid(),
            "Offer",
            "Desc",
            "BakeryAndPastry",
            "Loaf",
            "Published",
            quantity,
            Now,
            Now.AddMinutes(windowMinutes),
            Now.AddHours(expiresInHours),
            "Colombo",
            "Colombo 01",
            6.9271,
            79.8612,
            "Ambient",
            "Contains wheat",
            Now.AddHours(-1),
            Now.AddHours(expiresInHours + 1),
            true,
            distanceMeters);

    [Fact]
    public void Rank_PrioritizesCloserUrgentFeasibleCapacityFitOffersDeterministically()
    {
        var bestId = Guid.NewGuid();
        var farSlowId = Guid.NewGuid();
        var tightWindowId = Guid.NewGuid();

        var best = Candidate(bestId, distanceMeters: 500, expiresInHours: 1.5, quantity: 10m, windowMinutes: 90);
        var tight = Candidate(tightWindowId, distanceMeters: 500, expiresInHours: 1.5, quantity: 10m, windowMinutes: 15);
        var farSlow = Candidate(farSlowId, distanceMeters: 9000, expiresInHours: 20, quantity: 2m, windowMinutes: 120);

        var ranked = OfferDiscoveryRanker.Rank([farSlow, tight, best], Now, maxRadiusMeters: 10_000, recipientCapacityUnits: 10m);

        Assert.Equal([bestId, tightWindowId, farSlowId], ranked.Select(r => r.OfferId).ToArray());
    }

    [Fact]
    public void Rank_BreaksExactScoreTiesDeterministicallyByOfferId()
    {
        var idLow = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var idHigh = Guid.Parse("00000000-0000-0000-0000-000000000002");

        var a = Candidate(idHigh, 1000, 3, 5m);
        var b = Candidate(idLow, 1000, 3, 5m);

        var ranked = OfferDiscoveryRanker.Rank([a, b], Now, maxRadiusMeters: 10_000);
        Assert.Equal([idLow, idHigh], ranked.Select(r => r.OfferId).ToArray());
    }

    [Fact]
    public void RankingRulesDoc_ExistsAndDocumentsDeterministicWeights()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var docPath = Path.Combine(root, "docs", "discovery", "matching-and-ranking-rules.md");

        Assert.True(File.Exists(docPath), $"Expected doc at {docPath}");
        var content = File.ReadAllText(docPath);
        Assert.Contains("100-point", content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Distance", content, StringComparison.Ordinal);
        Assert.Contains("Urgency", content, StringComparison.Ordinal);
        Assert.Contains("Capacity", content, StringComparison.Ordinal);
        Assert.Contains("Feasibility", content, StringComparison.Ordinal);
    }
}
