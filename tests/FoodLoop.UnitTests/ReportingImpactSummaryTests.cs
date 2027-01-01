using FoodLoop.Modules.Reporting.Application;
using FoodLoop.Modules.Reporting.Options;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class ReportingImpactSummaryTests
{
    private sealed class StubDonorGuard(DonorOfferAccessResult result) : IDonorOrganizationGuard
    {
        public Task<DonorOfferAccessResult> CheckDraftAccessAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(result);

        public Task<DonorOfferAccessResult> CheckPublishEligibilityAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(result);
    }

    private sealed class StubRecipientGuard(RecipientDiscoveryAccessResult result) : IRecipientOrganizationGuard
    {
        public Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(Guid recipientOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(result);
    }

    private sealed class StubHistoryReadSource : IDonationHistoryReadSource
    {
        public Task<PagedDonationHistoryResponse> GetDonorHistoryAsync(Guid donorOrganizationId, int page, int pageSize, CancellationToken cancellationToken)
            => Task.FromResult(new PagedDonationHistoryResponse([], page, pageSize, 0));

        public Task<PagedDonationHistoryResponse> GetRecipientHistoryAsync(Guid recipientOrganizationId, int page, int pageSize, CancellationToken cancellationToken)
            => Task.FromResult(new PagedDonationHistoryResponse([], page, pageSize, 0));
    }

    private sealed class CapturingQuantityReadSource : IQuantityMetricsReadSource
    {
        public DateTimeOffset? CapturedFromUtc { get; private set; }
        public DateTimeOffset? CapturedToUtc { get; private set; }

        public Task<IReadOnlyList<UnitQuantityMetricsDto>> GetQuantityMetricsAsync(
            Guid? donorOrganizationId, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, CancellationToken cancellationToken)
        {
            CapturedFromUtc = fromUtc;
            CapturedToUtc = toUtc;
            return Task.FromResult<IReadOnlyList<UnitQuantityMetricsDto>>([]);
        }
    }

    private sealed class CapturingOfferImpactReadSource : IOfferImpactReadSource
    {
        public DateTimeOffset? CapturedFromUtc { get; private set; }
        public DateTimeOffset? CapturedToUtc { get; private set; }

        public Task<OfferImpactCountsDto> GetOfferImpactCountsAsync(
            Guid? donorOrganizationId, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, CancellationToken cancellationToken)
        {
            CapturedFromUtc = fromUtc;
            CapturedToUtc = toUtc;
            return Task.FromResult(new OfferImpactCountsDto(5, 3));
        }

        public Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetPublishedOfferTimestampsAsync(
            Guid? donorOrganizationId, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyDictionary<Guid, DateTimeOffset>>(new Dictionary<Guid, DateTimeOffset>());
    }

    private sealed class CapturingClaimImpactReadSource : IClaimImpactReadSource
    {
        public DateTimeOffset? CapturedFromUtc { get; private set; }
        public DateTimeOffset? CapturedToUtc { get; private set; }

        public Task<ClaimImpactCountsDto> GetClaimImpactCountsAsync(
            Guid? donorOrganizationId, Guid? recipientOrganizationId, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, CancellationToken cancellationToken)
        {
            CapturedFromUtc = fromUtc;
            CapturedToUtc = toUtc;
            return Task.FromResult(new ClaimImpactCountsDto(7, 4, 2, 1));
        }

        public Task<IReadOnlyList<UnitQuantityMetricsDto>> GetRecipientQuantityMetricsAsync(
            Guid recipientOrganizationId, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<UnitQuantityMetricsDto>>([
                new UnitQuantityMetricsDto("Kilogram", 12m, 0m, 2m, 8m, 1m, 1m)
            ]);

        public Task<CollectionDeadlineMetricsDto> GetCollectionDeadlineMetricsAsync(
            Guid? donorOrganizationId, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, CancellationToken cancellationToken)
            => Task.FromResult(new CollectionDeadlineMetricsDto(0, 0, 0, null));

        public Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetFirstClaimTimestampsByOfferAsync(
            IReadOnlyCollection<Guid> offerIds, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyDictionary<Guid, DateTimeOffset>>(new Dictionary<Guid, DateTimeOffset>());

        public Task<CancellationAndNoShowMetricsDto> GetCancellationAndNoShowMetricsAsync(
            Guid? donorOrganizationId, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, CancellationToken cancellationToken)
            => Task.FromResult(new CancellationAndNoShowMetricsDto(0, 0, 0, 0, 0, null, null, "TotalClaimsCreatedInWindow", "TotalClaimsCreatedInWindow"));
    }

    private sealed class StubModerationMetricsReadSource : IModerationMetricsReadSource
    {
        public Task<SafetyReportResolutionMetricsDto> GetSafetyReportResolutionMetricsAsync(
            Guid? targetOrganizationId, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, CancellationToken cancellationToken)
            => Task.FromResult(new SafetyReportResolutionMetricsDto(0, 0, 0, null, null, "TotalIssuesReportedInWindow"));
    }

    [Fact]
    public async Task GetDonorImpactSummaryAsync_NormalizesOffsetsToUtc()
    {
        var qtySource = new CapturingQuantityReadSource();
        var offerSource = new CapturingOfferImpactReadSource();
        var claimSource = new CapturingClaimImpactReadSource();

        var service = new ReportingService(
            new StubDonorGuard(new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed)),
            new StubRecipientGuard(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed)),
            new StubHistoryReadSource(),
            qtySource,
            offerSource,
            claimSource,
            new StubModerationMetricsReadSource(),
            new ImpactEstimateCalculator(Microsoft.Extensions.Options.Options.Create(new ImpactEstimateOptions())));

        var offsetPlus530 = new DateTimeOffset(2026, 12, 27, 5, 30, 0, TimeSpan.FromMinutes(330)); // 00:00:00Z
        var endPlus530 = new DateTimeOffset(2026, 12, 28, 5, 30, 0, TimeSpan.FromMinutes(330));   // 2026-12-28T00:00:00Z

        var result = await service.GetDonorImpactSummaryAsync(Guid.NewGuid(), Guid.NewGuid(), offsetPlus530, endPlus530, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("Donor", result.Value.Scope);
        Assert.Equal(TimeSpan.Zero, result.Value.FromUtc!.Value.Offset);
        Assert.Equal(TimeSpan.Zero, result.Value.ToUtc!.Value.Offset);
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero), offerSource.CapturedFromUtc);
        Assert.Equal(new DateTimeOffset(2026, 12, 28, 0, 0, 0, TimeSpan.Zero), claimSource.CapturedToUtc);
        Assert.Equal(5, result.Value.Counts.TotalOffersPublished);
        Assert.Equal(4, result.Value.Counts.CollectedClaims);
    }

    [Fact]
    public async Task GetRecipientImpactSummaryAsync_EnforcesRecipientGuard_AndReturnsScopedCounts()
    {
        var service = new ReportingService(
            new StubDonorGuard(new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed)),
            new StubRecipientGuard(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Forbidden, "Denied")),
            new StubHistoryReadSource(),
            new CapturingQuantityReadSource(),
            new CapturingOfferImpactReadSource(),
            new CapturingClaimImpactReadSource(),
            new StubModerationMetricsReadSource(),
            new ImpactEstimateCalculator(Microsoft.Extensions.Options.Options.Create(new ImpactEstimateOptions())));

        var forbiddenResult = await service.GetRecipientImpactSummaryAsync(Guid.NewGuid(), Guid.NewGuid(), null, null, CancellationToken.None);
        Assert.True(forbiddenResult.IsFailure);
        Assert.Equal("Reporting.RecipientAccessForbidden", forbiddenResult.Error.Code);

        var allowedService = new ReportingService(
            new StubDonorGuard(new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed)),
            new StubRecipientGuard(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed)),
            new StubHistoryReadSource(),
            new CapturingQuantityReadSource(),
            new CapturingOfferImpactReadSource(),
            new CapturingClaimImpactReadSource(),
            new StubModerationMetricsReadSource(),
            new ImpactEstimateCalculator(Microsoft.Extensions.Options.Options.Create(new ImpactEstimateOptions())));

        var okResult = await allowedService.GetRecipientImpactSummaryAsync(Guid.NewGuid(), Guid.NewGuid(), null, null, CancellationToken.None);
        Assert.True(okResult.IsSuccess);
        Assert.Equal("Recipient", okResult.Value.Scope);
        Assert.Equal(7, okResult.Value.Counts.TotalClaimsCreated);
        Assert.Single(okResult.Value.QuantitiesByUnit);
    }
}
