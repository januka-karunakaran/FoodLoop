using FoodLoop.Modules.Reporting.Application;
using FoodLoop.Modules.Reporting.Options;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class ReportingDonationHistoryTests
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

    private sealed class StubDonationHistoryReadSource(
        PagedDonationHistoryResponse donorResponse,
        PagedDonationHistoryResponse recipientResponse) : IDonationHistoryReadSource
    {
        public Guid? LastDonorOrgId { get; private set; }
        public Guid? LastRecipientOrgId { get; private set; }
        public int LastPage { get; private set; }
        public int LastPageSize { get; private set; }

        public Task<PagedDonationHistoryResponse> GetDonorHistoryAsync(
            Guid donorOrganizationId,
            int page,
            int pageSize,
            CancellationToken cancellationToken)
        {
            LastDonorOrgId = donorOrganizationId;
            LastPage = page;
            LastPageSize = pageSize;
            return Task.FromResult(donorResponse);
        }

        public Task<PagedDonationHistoryResponse> GetRecipientHistoryAsync(
            Guid recipientOrganizationId,
            int page,
            int pageSize,
            CancellationToken cancellationToken)
        {
            LastRecipientOrgId = recipientOrganizationId;
            LastPage = page;
            LastPageSize = pageSize;
            return Task.FromResult(recipientResponse);
        }
    }

    private sealed class StubQuantityMetricsReadSource : IQuantityMetricsReadSource
    {
        public Task<IReadOnlyList<UnitQuantityMetricsDto>> GetQuantityMetricsAsync(
            Guid? donorOrganizationId, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<UnitQuantityMetricsDto>>([]);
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

    [Theory]
    [InlineData(0, 20)]
    [InlineData(-1, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task GetDonorHistoryAsync_RejectsInvalidPagination(int page, int pageSize)
    {
        var empty = new PagedDonationHistoryResponse([], page, pageSize, 0);
        var service = new ReportingService(
            new StubDonorGuard(new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed)),
            new StubRecipientGuard(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed)),
            new StubDonationHistoryReadSource(empty, empty),
            new StubQuantityMetricsReadSource(),
            new StubOfferImpactReadSource(),
            new StubClaimImpactReadSource(),
            new StubModerationMetricsReadSource(),
            new ImpactEstimateCalculator(Microsoft.Extensions.Options.Options.Create(new ImpactEstimateOptions())));

        var result = await service.GetDonorHistoryAsync(Guid.NewGuid(), Guid.NewGuid(), page, pageSize, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Contains("Reporting.InvalidPage", result.Error.Code, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetDonorHistoryAsync_ReturnsForbidden_WhenActorIsNotAuthorizedMember()
    {
        var empty = new PagedDonationHistoryResponse([], 1, 20, 0);
        var service = new ReportingService(
            new StubDonorGuard(new DonorOfferAccessResult(DonorOfferAccessStatus.Forbidden, "Not a member.")),
            new StubRecipientGuard(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed)),
            new StubDonationHistoryReadSource(empty, empty),
            new StubQuantityMetricsReadSource(),
            new StubOfferImpactReadSource(),
            new StubClaimImpactReadSource(),
            new StubModerationMetricsReadSource(),
            new ImpactEstimateCalculator(Microsoft.Extensions.Options.Options.Create(new ImpactEstimateOptions())));

        var result = await service.GetDonorHistoryAsync(Guid.NewGuid(), Guid.NewGuid(), 1, 20, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("Reporting.DonorAccessForbidden", result.Error.Code);
    }

    [Fact]
    public async Task GetRecipientHistoryAsync_ReturnsNotFound_WhenOrganizationMissing()
    {
        var empty = new PagedDonationHistoryResponse([], 1, 20, 0);
        var service = new ReportingService(
            new StubDonorGuard(new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed)),
            new StubRecipientGuard(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.OrganizationNotFound, "Missing.")),
            new StubDonationHistoryReadSource(empty, empty),
            new StubQuantityMetricsReadSource(),
            new StubOfferImpactReadSource(),
            new StubClaimImpactReadSource(),
            new StubModerationMetricsReadSource(),
            new ImpactEstimateCalculator(Microsoft.Extensions.Options.Options.Create(new ImpactEstimateOptions())));

        var result = await service.GetRecipientHistoryAsync(Guid.NewGuid(), Guid.NewGuid(), 1, 20, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("Reporting.OrganizationNotFound", result.Error.Code);
    }

    [Fact]
    public async Task GetDonorAndRecipientHistoryAsync_ReturnScopedPagedResults_WhenAllowed()
    {
        var donorId = Guid.NewGuid();
        var recipientId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var donorItem = new DonationHistoryItemDto(
            Guid.NewGuid(), Guid.NewGuid(), donorId, recipientId, "Collected", 12.5m, "KG", now.AddHours(2), now, now.AddHours(-1));
        var recipientItem = new DonationHistoryItemDto(
            Guid.NewGuid(), Guid.NewGuid(), donorId, recipientId, "Reserved", 5.0m, "KG", now.AddHours(3), null, now);

        var readSource = new StubDonationHistoryReadSource(
            new PagedDonationHistoryResponse([donorItem], 2, 10, 15),
            new PagedDonationHistoryResponse([recipientItem], 1, 25, 1));

        var service = new ReportingService(
            new StubDonorGuard(new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed)),
            new StubRecipientGuard(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed)),
            readSource,
            new StubQuantityMetricsReadSource(),
            new StubOfferImpactReadSource(),
            new StubClaimImpactReadSource(),
            new StubModerationMetricsReadSource(),
            new ImpactEstimateCalculator(Microsoft.Extensions.Options.Options.Create(new ImpactEstimateOptions())));

        var donorResult = await service.GetDonorHistoryAsync(donorId, Guid.NewGuid(), 2, 10, CancellationToken.None);
        var recipientResult = await service.GetRecipientHistoryAsync(recipientId, Guid.NewGuid(), 1, 25, CancellationToken.None);

        Assert.True(donorResult.IsSuccess);
        Assert.Equal(donorId, readSource.LastDonorOrgId);
        Assert.Single(donorResult.Value.Items);
        Assert.Equal(15, donorResult.Value.TotalCount);

        Assert.True(recipientResult.IsSuccess);
        Assert.Equal(recipientId, readSource.LastRecipientOrgId);
        Assert.Single(recipientResult.Value.Items);
        Assert.Equal(1, recipientResult.Value.TotalCount);
    }
}
