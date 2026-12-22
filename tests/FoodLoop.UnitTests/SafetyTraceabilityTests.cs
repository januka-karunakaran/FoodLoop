using FoodLoop.Modules.Safety.Domain;

namespace FoodLoop.UnitTests;

public sealed class SafetyTraceabilityTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Register_DoesNotInventClaimOrCollectionLinkage()
    {
        var offerId = Guid.NewGuid();
        var donorOrgId = Guid.NewGuid();

        var link = OfferTraceLink.Register(offerId, donorOrgId, "  BATCH-2026-A  ", FixedNow);

        Assert.StartsWith("FL-TRC-2026-", link.TraceCode, StringComparison.Ordinal);
        Assert.Equal("BATCH-2026-A", link.DonorBatchReference);
        Assert.Null(link.ClaimId);
        Assert.Null(link.ClaimLinkedAtUtc);
        Assert.Null(link.CollectionId);
        Assert.Null(link.CollectionLinkedAtUtc);
    }

    [Fact]
    public void LinkClaimAndCollection_EnforcesStrictOrderAndNoConflicts()
    {
        var link = OfferTraceLink.Register(Guid.NewGuid(), Guid.NewGuid(), null, FixedNow);
        var claimId = Guid.NewGuid();
        var collectionId = Guid.NewGuid();

        // Cannot link collection before claim
        var premature = link.LinkCollection(collectionId, FixedNow.AddMinutes(5));
        Assert.True(premature.IsFailure);
        Assert.Equal("safety.trace_claim_required_before_collection", premature.Error.Code);
        Assert.Null(link.CollectionId);

        // Link claim
        var claimResult = link.LinkClaim(claimId, FixedNow.AddMinutes(10));
        Assert.True(claimResult.IsSuccess);
        Assert.Equal(claimId, link.ClaimId);
        Assert.Null(link.CollectionId);

        // Duplicate/conflicting claim rejected
        Assert.Equal("safety.trace_claim_already_linked", link.LinkClaim(claimId, FixedNow.AddMinutes(11)).Error.Code);
        Assert.Equal("safety.trace_claim_conflict", link.LinkClaim(Guid.NewGuid(), FixedNow.AddMinutes(11)).Error.Code);

        // Link collection
        var collectionResult = link.LinkCollection(collectionId, FixedNow.AddMinutes(20));
        Assert.True(collectionResult.IsSuccess);
        Assert.Equal(collectionId, link.CollectionId);

        // Duplicate/conflicting collection rejected
        Assert.Equal("safety.trace_collection_already_linked", link.LinkCollection(collectionId, FixedNow.AddMinutes(21)).Error.Code);
        Assert.Equal("safety.trace_collection_conflict", link.LinkCollection(Guid.NewGuid(), FixedNow.AddMinutes(21)).Error.Code);
    }
}
