using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Reporting.Application;

/// <summary>
/// Application service for scoped reporting, donation history, impact metrics, and audit queries.
/// </summary>
public interface IReportingService
{
    Task<Result<PagedDonationHistoryResponse>> GetDonorHistoryAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<Result<PagedDonationHistoryResponse>> GetRecipientHistoryAsync(
        Guid recipientOrganizationId,
        Guid actorAccountId,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<Result<QuantityMetricsResponse>> GetDonorQuantityMetricsAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);

    Task<Result<QuantityMetricsResponse>> GetPlatformQuantityMetricsAsync(
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);

    Task<Result<ImpactSummaryResponse>> GetDonorImpactSummaryAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);

    Task<Result<ImpactSummaryResponse>> GetRecipientImpactSummaryAsync(
        Guid recipientOrganizationId,
        Guid actorAccountId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);

    Task<Result<ImpactSummaryResponse>> GetPlatformImpactSummaryAsync(
        Guid? donorOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);

    Task<Result<ImpactEstimatesResponse>> GetDonorImpactEstimatesAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);

    Task<Result<ImpactEstimatesResponse>> GetRecipientImpactEstimatesAsync(
        Guid recipientOrganizationId,
        Guid actorAccountId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);

    Task<Result<ImpactEstimatesResponse>> GetPlatformImpactEstimatesAsync(
        Guid? donorOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);

    Task<Result<TimelinessMetricsResponse>> GetDonorTimelinessMetricsAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);

    Task<Result<TimelinessMetricsResponse>> GetPlatformTimelinessMetricsAsync(
        Guid? donorOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);

    Task<Result<ReliabilityMetricsResponse>> GetDonorReliabilityMetricsAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);

    Task<Result<ReliabilityMetricsResponse>> GetPlatformReliabilityMetricsAsync(
        Guid? donorOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);
}

/// <summary>
/// Enforces tenant isolation and pagination bounds before delegating donation history queries.
/// </summary>
public sealed class ReportingService(
    IDonorOrganizationGuard donorGuard,
    IRecipientOrganizationGuard recipientGuard,
    IDonationHistoryReadSource historyReadSource,
    IQuantityMetricsReadSource quantityMetricsReadSource,
    IOfferImpactReadSource offerImpactReadSource,
    IClaimImpactReadSource claimImpactReadSource,
    IModerationMetricsReadSource moderationMetricsReadSource,
    IImpactEstimateCalculator estimateCalculator) : IReportingService
{
    public const int MaxPageSize = 100;

    public async Task<Result<PagedDonationHistoryResponse>> GetDonorHistoryAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var paginationError = ValidatePagination(page, pageSize);
        if (paginationError is not null)
        {
            return Result.Failure<PagedDonationHistoryResponse>(paginationError);
        }

        var access = await donorGuard.CheckDraftAccessAsync(donorOrganizationId, actorAccountId, cancellationToken);
        if (access.Status == DonorOfferAccessStatus.OrganizationNotFound)
        {
            return Result.Failure<PagedDonationHistoryResponse>(
                new Error("Reporting.OrganizationNotFound", access.FailureReason ?? "Donor organization was not found."));
        }

        if (access.Status != DonorOfferAccessStatus.Allowed)
        {
            return Result.Failure<PagedDonationHistoryResponse>(
                new Error("Reporting.DonorAccessForbidden", access.FailureReason ?? "Actor is not authorized to view donor history for this organization."));
        }

        var response = await historyReadSource.GetDonorHistoryAsync(donorOrganizationId, page, pageSize, cancellationToken);
        return Result.Success(response);
    }

    public async Task<Result<PagedDonationHistoryResponse>> GetRecipientHistoryAsync(
        Guid recipientOrganizationId,
        Guid actorAccountId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var paginationError = ValidatePagination(page, pageSize);
        if (paginationError is not null)
        {
            return Result.Failure<PagedDonationHistoryResponse>(paginationError);
        }

        var access = await recipientGuard.CheckDiscoveryAccessAsync(recipientOrganizationId, actorAccountId, cancellationToken);
        if (access.Status == RecipientDiscoveryAccessStatus.OrganizationNotFound)
        {
            return Result.Failure<PagedDonationHistoryResponse>(
                new Error("Reporting.OrganizationNotFound", access.FailureReason ?? "Recipient organization was not found."));
        }

        if (access.Status != RecipientDiscoveryAccessStatus.Allowed)
        {
            return Result.Failure<PagedDonationHistoryResponse>(
                new Error("Reporting.RecipientAccessForbidden", access.FailureReason ?? "Actor is not authorized to view recipient history for this organization."));
        }

        var response = await historyReadSource.GetRecipientHistoryAsync(recipientOrganizationId, page, pageSize, cancellationToken);
        return Result.Success(response);
    }

    public async Task<Result<QuantityMetricsResponse>> GetDonorQuantityMetricsAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var dateError = ValidateDateRange(fromUtc, toUtc);
        if (dateError is not null)
        {
            return Result.Failure<QuantityMetricsResponse>(dateError);
        }

        var access = await donorGuard.CheckDraftAccessAsync(donorOrganizationId, actorAccountId, cancellationToken);
        if (access.Status == DonorOfferAccessStatus.OrganizationNotFound)
        {
            return Result.Failure<QuantityMetricsResponse>(
                new Error("Reporting.OrganizationNotFound", access.FailureReason ?? "Donor organization was not found."));
        }

        if (access.Status != DonorOfferAccessStatus.Allowed)
        {
            return Result.Failure<QuantityMetricsResponse>(
                new Error("Reporting.DonorAccessForbidden", access.FailureReason ?? "Actor is not authorized to view donor metrics for this organization."));
        }

        var byUnit = await quantityMetricsReadSource.GetQuantityMetricsAsync(
            donorOrganizationId,
            fromUtc?.ToUniversalTime(),
            toUtc?.ToUniversalTime(),
            cancellationToken);

        return Result.Success(new QuantityMetricsResponse(donorOrganizationId, fromUtc?.ToUniversalTime(), toUtc?.ToUniversalTime(), byUnit));
    }

    public async Task<Result<QuantityMetricsResponse>> GetPlatformQuantityMetricsAsync(
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var dateError = ValidateDateRange(fromUtc, toUtc);
        if (dateError is not null)
        {
            return Result.Failure<QuantityMetricsResponse>(dateError);
        }

        var byUnit = await quantityMetricsReadSource.GetQuantityMetricsAsync(
            null,
            fromUtc?.ToUniversalTime(),
            toUtc?.ToUniversalTime(),
            cancellationToken);

        return Result.Success(new QuantityMetricsResponse(null, fromUtc?.ToUniversalTime(), toUtc?.ToUniversalTime(), byUnit));
    }

    public async Task<Result<ImpactSummaryResponse>> GetDonorImpactSummaryAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var dateError = ValidateDateRange(fromUtc, toUtc);
        if (dateError is not null)
        {
            return Result.Failure<ImpactSummaryResponse>(dateError);
        }

        var access = await donorGuard.CheckDraftAccessAsync(donorOrganizationId, actorAccountId, cancellationToken);
        if (access.Status == DonorOfferAccessStatus.OrganizationNotFound)
        {
            return Result.Failure<ImpactSummaryResponse>(
                new Error("Reporting.OrganizationNotFound", access.FailureReason ?? "Donor organization was not found."));
        }

        if (access.Status != DonorOfferAccessStatus.Allowed)
        {
            return Result.Failure<ImpactSummaryResponse>(
                new Error("Reporting.DonorAccessForbidden", access.FailureReason ?? "Actor is not authorized to view donor impact for this organization."));
        }

        var startUtc = fromUtc?.ToUniversalTime();
        var endUtc = toUtc?.ToUniversalTime();

        var offerCounts = await offerImpactReadSource.GetOfferImpactCountsAsync(donorOrganizationId, startUtc, endUtc, cancellationToken);
        var claimCounts = await claimImpactReadSource.GetClaimImpactCountsAsync(donorOrganizationId, null, startUtc, endUtc, cancellationToken);
        var byUnit = await quantityMetricsReadSource.GetQuantityMetricsAsync(donorOrganizationId, startUtc, endUtc, cancellationToken);

        return Result.Success(new ImpactSummaryResponse(
            donorOrganizationId,
            "Donor",
            startUtc,
            endUtc,
            new ImpactSummaryCountsDto(
                offerCounts.TotalOffersPublished,
                offerCounts.CompletedOffers,
                claimCounts.TotalClaimsCreated,
                claimCounts.CollectedClaims,
                claimCounts.CancelledClaims,
                claimCounts.ExpiredClaims),
            byUnit));
    }

    public async Task<Result<ImpactSummaryResponse>> GetRecipientImpactSummaryAsync(
        Guid recipientOrganizationId,
        Guid actorAccountId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var dateError = ValidateDateRange(fromUtc, toUtc);
        if (dateError is not null)
        {
            return Result.Failure<ImpactSummaryResponse>(dateError);
        }

        var access = await recipientGuard.CheckDiscoveryAccessAsync(recipientOrganizationId, actorAccountId, cancellationToken);
        if (access.Status == RecipientDiscoveryAccessStatus.OrganizationNotFound)
        {
            return Result.Failure<ImpactSummaryResponse>(
                new Error("Reporting.OrganizationNotFound", access.FailureReason ?? "Recipient organization was not found."));
        }

        if (access.Status != RecipientDiscoveryAccessStatus.Allowed)
        {
            return Result.Failure<ImpactSummaryResponse>(
                new Error("Reporting.RecipientAccessForbidden", access.FailureReason ?? "Actor is not authorized to view recipient impact for this organization."));
        }

        var startUtc = fromUtc?.ToUniversalTime();
        var endUtc = toUtc?.ToUniversalTime();

        var claimCounts = await claimImpactReadSource.GetClaimImpactCountsAsync(null, recipientOrganizationId, startUtc, endUtc, cancellationToken);
        var byUnit = await claimImpactReadSource.GetRecipientQuantityMetricsAsync(recipientOrganizationId, startUtc, endUtc, cancellationToken);

        return Result.Success(new ImpactSummaryResponse(
            recipientOrganizationId,
            "Recipient",
            startUtc,
            endUtc,
            new ImpactSummaryCountsDto(
                0,
                0,
                claimCounts.TotalClaimsCreated,
                claimCounts.CollectedClaims,
                claimCounts.CancelledClaims,
                claimCounts.ExpiredClaims),
            byUnit));
    }

    public async Task<Result<ImpactSummaryResponse>> GetPlatformImpactSummaryAsync(
        Guid? donorOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var dateError = ValidateDateRange(fromUtc, toUtc);
        if (dateError is not null)
        {
            return Result.Failure<ImpactSummaryResponse>(dateError);
        }

        var startUtc = fromUtc?.ToUniversalTime();
        var endUtc = toUtc?.ToUniversalTime();

        var offerCounts = await offerImpactReadSource.GetOfferImpactCountsAsync(donorOrganizationId, startUtc, endUtc, cancellationToken);
        var claimCounts = await claimImpactReadSource.GetClaimImpactCountsAsync(donorOrganizationId, null, startUtc, endUtc, cancellationToken);
        var byUnit = await quantityMetricsReadSource.GetQuantityMetricsAsync(donorOrganizationId, startUtc, endUtc, cancellationToken);

        return Result.Success(new ImpactSummaryResponse(
            donorOrganizationId,
            donorOrganizationId.HasValue ? "Donor" : "Platform",
            startUtc,
            endUtc,
            new ImpactSummaryCountsDto(
                offerCounts.TotalOffersPublished,
                offerCounts.CompletedOffers,
                claimCounts.TotalClaimsCreated,
                claimCounts.CollectedClaims,
                claimCounts.CancelledClaims,
                claimCounts.ExpiredClaims),
            byUnit));
    }

    public async Task<Result<ImpactEstimatesResponse>> GetDonorImpactEstimatesAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var summaryResult = await GetDonorImpactSummaryAsync(donorOrganizationId, actorAccountId, fromUtc, toUtc, cancellationToken);
        if (summaryResult.IsFailure)
        {
            return Result.Failure<ImpactEstimatesResponse>(summaryResult.Error);
        }

        var s = summaryResult.Value;
        return estimateCalculator.Calculate(s.OrganizationId, s.Scope, s.FromUtc, s.ToUtc, s.QuantitiesByUnit);
    }

    public async Task<Result<ImpactEstimatesResponse>> GetRecipientImpactEstimatesAsync(
        Guid recipientOrganizationId,
        Guid actorAccountId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var summaryResult = await GetRecipientImpactSummaryAsync(recipientOrganizationId, actorAccountId, fromUtc, toUtc, cancellationToken);
        if (summaryResult.IsFailure)
        {
            return Result.Failure<ImpactEstimatesResponse>(summaryResult.Error);
        }

        var s = summaryResult.Value;
        return estimateCalculator.Calculate(s.OrganizationId, s.Scope, s.FromUtc, s.ToUtc, s.QuantitiesByUnit);
    }

    public async Task<Result<ImpactEstimatesResponse>> GetPlatformImpactEstimatesAsync(
        Guid? donorOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var summaryResult = await GetPlatformImpactSummaryAsync(donorOrganizationId, fromUtc, toUtc, cancellationToken);
        if (summaryResult.IsFailure)
        {
            return Result.Failure<ImpactEstimatesResponse>(summaryResult.Error);
        }

        var s = summaryResult.Value;
        return estimateCalculator.Calculate(s.OrganizationId, s.Scope, s.FromUtc, s.ToUtc, s.QuantitiesByUnit);
    }

    public async Task<Result<TimelinessMetricsResponse>> GetDonorTimelinessMetricsAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var dateError = ValidateDateRange(fromUtc, toUtc);
        if (dateError is not null)
        {
            return Result.Failure<TimelinessMetricsResponse>(dateError);
        }

        var access = await donorGuard.CheckDraftAccessAsync(donorOrganizationId, actorAccountId, cancellationToken);
        if (access.Status == DonorOfferAccessStatus.OrganizationNotFound)
        {
            return Result.Failure<TimelinessMetricsResponse>(
                new Error("Reporting.OrganizationNotFound", access.FailureReason ?? "Donor organization was not found."));
        }

        if (access.Status != DonorOfferAccessStatus.Allowed)
        {
            return Result.Failure<TimelinessMetricsResponse>(
                new Error("Reporting.DonorAccessForbidden", access.FailureReason ?? "Actor is not authorized to view timeliness metrics for this organization."));
        }

        return Result.Success(await BuildTimelinessResponseAsync(donorOrganizationId, "Donor", fromUtc, toUtc, cancellationToken));
    }

    public async Task<Result<TimelinessMetricsResponse>> GetPlatformTimelinessMetricsAsync(
        Guid? donorOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var dateError = ValidateDateRange(fromUtc, toUtc);
        if (dateError is not null)
        {
            return Result.Failure<TimelinessMetricsResponse>(dateError);
        }

        return Result.Success(await BuildTimelinessResponseAsync(
            donorOrganizationId,
            donorOrganizationId.HasValue ? "Donor" : "Platform",
            fromUtc,
            toUtc,
            cancellationToken));
    }

    private async Task<TimelinessMetricsResponse> BuildTimelinessResponseAsync(
        Guid? donorOrganizationId,
        string scope,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var startUtc = fromUtc?.ToUniversalTime();
        var endUtc = toUtc?.ToUniversalTime();

        var collectionMetrics = await claimImpactReadSource.GetCollectionDeadlineMetricsAsync(
            donorOrganizationId, startUtc, endUtc, cancellationToken);

        var publishedOffers = await offerImpactReadSource.GetPublishedOfferTimestampsAsync(
            donorOrganizationId, startUtc, endUtc, cancellationToken);

        var firstClaims = await claimImpactReadSource.GetFirstClaimTimestampsByOfferAsync(
            publishedOffers.Keys.ToList(), cancellationToken);

        var timeToFirstClaim = ComputeTimeToFirstClaim(publishedOffers, firstClaims);

        return new TimelinessMetricsResponse(
            donorOrganizationId,
            scope,
            startUtc,
            endUtc,
            collectionMetrics,
            timeToFirstClaim);
    }

    public static TimeToFirstClaimMetricsDto ComputeTimeToFirstClaim(
        IReadOnlyDictionary<Guid, DateTimeOffset> publishedOffers,
        IReadOnlyDictionary<Guid, DateTimeOffset> firstClaimsByOffer)
    {
        var publishedCount = publishedOffers.Count;
        if (publishedCount == 0)
        {
            return new TimeToFirstClaimMetricsDto(0, 0, 0, null, null, null, null);
        }

        var durations = new List<double>();
        foreach (var (offerId, publishedAt) in publishedOffers)
        {
            if (firstClaimsByOffer.TryGetValue(offerId, out var firstClaimAt))
            {
                durations.Add(Math.Max(0d, (firstClaimAt - publishedAt).TotalSeconds));
            }
        }

        var withClaims = durations.Count;
        var withoutClaims = publishedCount - withClaims;
        if (withClaims == 0)
        {
            return new TimeToFirstClaimMetricsDto(publishedCount, 0, withoutClaims, null, null, null, null);
        }

        durations.Sort();
        var avg = Math.Round(durations.Average(), 2);
        var median = withClaims % 2 == 1
            ? Math.Round(durations[withClaims / 2], 2)
            : Math.Round((durations[(withClaims / 2) - 1] + durations[withClaims / 2]) / 2d, 2);
        var min = Math.Round(durations[0], 2);
        var max = Math.Round(durations[^1], 2);

        return new TimeToFirstClaimMetricsDto(publishedCount, withClaims, withoutClaims, avg, median, min, max);
    }

    public async Task<Result<ReliabilityMetricsResponse>> GetDonorReliabilityMetricsAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var dateError = ValidateDateRange(fromUtc, toUtc);
        if (dateError is not null)
        {
            return Result.Failure<ReliabilityMetricsResponse>(dateError);
        }

        var access = await donorGuard.CheckDraftAccessAsync(donorOrganizationId, actorAccountId, cancellationToken);
        if (access.Status == DonorOfferAccessStatus.OrganizationNotFound)
        {
            return Result.Failure<ReliabilityMetricsResponse>(
                new Error("Reporting.OrganizationNotFound", access.FailureReason ?? "Donor organization was not found."));
        }

        if (access.Status != DonorOfferAccessStatus.Allowed)
        {
            return Result.Failure<ReliabilityMetricsResponse>(
                new Error("Reporting.DonorAccessForbidden", access.FailureReason ?? "Actor is not authorized to view reliability metrics for this organization."));
        }

        return Result.Success(await BuildReliabilityResponseAsync(donorOrganizationId, "Donor", fromUtc, toUtc, cancellationToken));
    }

    public async Task<Result<ReliabilityMetricsResponse>> GetPlatformReliabilityMetricsAsync(
        Guid? donorOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var dateError = ValidateDateRange(fromUtc, toUtc);
        if (dateError is not null)
        {
            return Result.Failure<ReliabilityMetricsResponse>(dateError);
        }

        return Result.Success(await BuildReliabilityResponseAsync(
            donorOrganizationId,
            donorOrganizationId.HasValue ? "Donor" : "Platform",
            fromUtc,
            toUtc,
            cancellationToken));
    }

    private async Task<ReliabilityMetricsResponse> BuildReliabilityResponseAsync(
        Guid? donorOrganizationId,
        string scope,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var startUtc = fromUtc?.ToUniversalTime();
        var endUtc = toUtc?.ToUniversalTime();

        var cancellationAndNoShow = await claimImpactReadSource.GetCancellationAndNoShowMetricsAsync(
            donorOrganizationId, startUtc, endUtc, cancellationToken);

        var safetyResolution = await moderationMetricsReadSource.GetSafetyReportResolutionMetricsAsync(
            donorOrganizationId, startUtc, endUtc, cancellationToken);

        return new ReliabilityMetricsResponse(
            donorOrganizationId,
            scope,
            startUtc,
            endUtc,
            cancellationAndNoShow,
            safetyResolution);
    }

    private static Error? ValidateDateRange(DateTimeOffset? fromUtc, DateTimeOffset? toUtc)
    {
        if (fromUtc.HasValue && toUtc.HasValue && fromUtc.Value > toUtc.Value)
        {
            return new Error("Reporting.InvalidDateRange", "fromUtc must be less than or equal to toUtc.");
        }

        return null;
    }

    private static Error? ValidatePagination(int page, int pageSize)
    {
        if (page < 1)
        {
            return new Error("Reporting.InvalidPage", "Page must be greater than or equal to 1.");
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            return new Error("Reporting.InvalidPageSize", $"PageSize must be between 1 and {MaxPageSize}.");
        }

        return null;
    }
}
