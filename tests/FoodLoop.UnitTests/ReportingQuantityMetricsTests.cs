using FoodLoop.Modules.Offers.Application;
using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Reporting.Application;
using FoodLoop.Modules.Reporting.Options;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class ReportingQuantityMetricsTests
{
    private sealed class StubDonorGuard(DonorOfferAccessResult result) : IDonorOrganizationGuard
    {
        public Task<DonorOfferAccessResult> CheckDraftAccessAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(result);

        public Task<DonorOfferAccessResult> CheckPublishEligibilityAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(result);
    }

    private sealed class StubRecipientGuard : IRecipientOrganizationGuard
    {
        public Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(Guid recipientOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed));
    }

    private sealed class StubHistoryReadSource : IDonationHistoryReadSource
    {
        public Task<PagedDonationHistoryResponse> GetDonorHistoryAsync(Guid donorOrganizationId, int page, int pageSize, CancellationToken cancellationToken)
            => Task.FromResult(new PagedDonationHistoryResponse([], page, pageSize, 0));

        public Task<PagedDonationHistoryResponse> GetRecipientHistoryAsync(Guid recipientOrganizationId, int page, int pageSize, CancellationToken cancellationToken)
            => Task.FromResult(new PagedDonationHistoryResponse([], page, pageSize, 0));
    }

    private sealed class StubQuantityReadSource(IReadOnlyList<UnitQuantityMetricsDto> data) : IQuantityMetricsReadSource
    {
        public Task<IReadOnlyList<UnitQuantityMetricsDto>> GetQuantityMetricsAsync(
            Guid? donorOrganizationId, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, CancellationToken cancellationToken)
            => Task.FromResult(data);
    }

    private sealed class StubOfferImpactReadSource : IOfferImpactReadSource
    {
        public Task<OfferImpactCountsDto> GetOfferImpactCountsAsync(
            Guid? donorOrganizationId, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, CancellationToken cancellationToken)
            => Task.FromResult(new OfferImpactCountsDto(0, 0));

        public Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetPublishedOfferTimestampsAsync(
            Guid? donorOrganizationId, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyDictionary<Guid, DateTimeOffset>>(new Dictionary<Guid, DateTimeOffset>());
    }

    private sealed class StubClaimImpactReadSource : IClaimImpactReadSource
    {
        public Task<ClaimImpactCountsDto> GetClaimImpactCountsAsync(
            Guid? donorOrganizationId, Guid? recipientOrganizationId, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, CancellationToken cancellationToken)
            => Task.FromResult(new ClaimImpactCountsDto(0, 0, 0, 0));

        public Task<IReadOnlyList<UnitQuantityMetricsDto>> GetRecipientQuantityMetricsAsync(
            Guid recipientOrganizationId, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<UnitQuantityMetricsDto>>([]);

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
    public void AggregateByUnit_PartitionsQuantitiesWithoutDoubleCounting()
    {
        var rows = new[]
        {
            // Active partially reserved offer: 100 total, 30 reserved, 20 collected -> 50 available
            new OfferQuantityMetricsReadSource.OfferQuantityRow(MeasurementUnit.Kilogram, FoodOfferStatus.PartiallyReserved, 100m, 30m, 20m),
            // Expired offer after partial collection: 50 total, 10 collected -> 40 expired
            new OfferQuantityMetricsReadSource.OfferQuantityRow(MeasurementUnit.Kilogram, FoodOfferStatus.Expired, 50m, 0m, 10m),
            // Cancelled offer: 25 total, 5 collected -> 20 cancelled
            new OfferQuantityMetricsReadSource.OfferQuantityRow(MeasurementUnit.Kilogram, FoodOfferStatus.Cancelled, 25m, 0m, 5m),
            // Separate unit: Portion
            new OfferQuantityMetricsReadSource.OfferQuantityRow(MeasurementUnit.Portion, FoodOfferStatus.Completed, 40m, 0m, 40m)
        };

        var result = OfferQuantityMetricsReadSource.AggregateByUnit(rows);

        Assert.Equal(2, result.Count);

        var kg = Assert.Single(result, r => r.Unit == nameof(MeasurementUnit.Kilogram));
        Assert.Equal(175m, kg.OfferedQuantity);
        Assert.Equal(50m, kg.AvailableQuantity);
        Assert.Equal(30m, kg.ReservedQuantity);
        Assert.Equal(35m, kg.CollectedQuantity);
        Assert.Equal(40m, kg.ExpiredQuantity);
        Assert.Equal(20m, kg.CancelledQuantity);
        Assert.Equal(kg.OfferedQuantity, kg.AvailableQuantity + kg.ReservedQuantity + kg.CollectedQuantity + kg.ExpiredQuantity + kg.CancelledQuantity);

        var portions = Assert.Single(result, r => r.Unit == nameof(MeasurementUnit.Portion));
        Assert.Equal(40m, portions.OfferedQuantity);
        Assert.Equal(40m, portions.CollectedQuantity);
        Assert.Equal(0m, portions.AvailableQuantity);
        Assert.Equal(0m, portions.ReservedQuantity);
        Assert.Equal(0m, portions.ExpiredQuantity);
        Assert.Equal(0m, portions.CancelledQuantity);
    }

    [Fact]
    public async Task GetDonorQuantityMetricsAsync_RejectsInvalidDateRange()
    {
        var service = new ReportingService(
            new StubDonorGuard(new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed)),
            new StubRecipientGuard(),
            new StubHistoryReadSource(),
            new StubQuantityReadSource([]),
            new StubOfferImpactReadSource(),
            new StubClaimImpactReadSource(),
            new StubModerationMetricsReadSource(),
            new ImpactEstimateCalculator(Microsoft.Extensions.Options.Options.Create(new ImpactEstimateOptions())));

        var now = DateTimeOffset.UtcNow;
        var result = await service.GetDonorQuantityMetricsAsync(Guid.NewGuid(), Guid.NewGuid(), now, now.AddHours(-1), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("Reporting.InvalidDateRange", result.Error.Code);
    }

    [Fact]
    public async Task GetDonorQuantityMetricsAsync_EnforcesDonorGuard()
    {
        var service = new ReportingService(
            new StubDonorGuard(new DonorOfferAccessResult(DonorOfferAccessStatus.Forbidden, "Forbidden")),
            new StubRecipientGuard(),
            new StubHistoryReadSource(),
            new StubQuantityReadSource([]),
            new StubOfferImpactReadSource(),
            new StubClaimImpactReadSource(),
            new StubModerationMetricsReadSource(),
            new ImpactEstimateCalculator(Microsoft.Extensions.Options.Options.Create(new ImpactEstimateOptions())));

        var result = await service.GetDonorQuantityMetricsAsync(Guid.NewGuid(), Guid.NewGuid(), null, null, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("Reporting.DonorAccessForbidden", result.Error.Code);
    }
}
