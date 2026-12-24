using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.Modules.Moderation.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Moderation.Application;

public sealed record ReportHandoverIssueRequest(
    IssueType IssueType,
    string Description);

public sealed record ReportOfferIssueRequest(
    IssueType IssueType,
    string Description);

public sealed record IssueReportResponse(
    Guid Id,
    Guid ReporterAccountId,
    Guid? ReporterOrganizationId,
    IssueTargetKind TargetKind,
    Guid? OfferId,
    Guid? ClaimId,
    Guid? PickupId,
    Guid? TargetOrganizationId,
    IssueType IssueType,
    string Description,
    IssueStatus Status,
    string? ResolutionReason,
    Guid? ResolvedByAccountId,
    DateTimeOffset? ResolvedAtUtc,
    DateTimeOffset CreatedAtUtc);

public interface IIssueReportingService
{
    Task<Result<IssueReportResponse>> ReportHandoverIssueAsync(
        Guid actorAccountId,
        Guid pickupId,
        ReportHandoverIssueRequest request,
        CancellationToken cancellationToken);

    Task<Result<IssueReportResponse>> ReportOfferIssueAsync(
        Guid actorAccountId,
        Guid offerId,
        ReportOfferIssueRequest request,
        CancellationToken cancellationToken);

    Task<Result<IssueReportResponse>> GetIssueByIdAsync(
        Guid actorAccountId,
        Guid issueId,
        bool isAdministrator,
        CancellationToken cancellationToken);
}

/// <summary>
/// Orchestrates issue report submission with organization ownership and target linkage checks.
/// </summary>
public sealed class IssueReportingService(
    IIssueReportRepository repository,
    TimeProvider timeProvider,
    IPickupIssueContextReader? pickupReader = null,
    IDonorOrganizationGuard? donorGuard = null,
    IRecipientOrganizationGuard? recipientGuard = null,
    IOfferIssueContextReader? offerReader = null) : IIssueReportingService
{
    public const int MaxReportsPerWindow = 5;
    public const int RateLimitWindowMinutes = 15;
    public async Task<Result<IssueReportResponse>> ReportHandoverIssueAsync(
        Guid actorAccountId,
        Guid pickupId,
        ReportHandoverIssueRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (actorAccountId == Guid.Empty || pickupId == Guid.Empty)
        {
            return Result.Failure<IssueReportResponse>(
                new Error("moderation.invalid_identifiers", "ActorAccountId and PickupId are required."));
        }

        if (pickupReader is null)
        {
            return Result.Failure<IssueReportResponse>(
                new Error("moderation.pickup_reader_unavailable", "Pickup context reader is not configured."));
        }

        var pickup = await pickupReader.GetPickupContextAsync(pickupId, cancellationToken);
        if (pickup is null)
        {
            return Result.Failure<IssueReportResponse>(
                new Error("pickup.not_found", "Pickup was not found."));
        }

        var (allowed, reporterOrgId, targetOrgId) = await ResolveHandoverReporterAsync(actorAccountId, pickup, cancellationToken);
        if (!allowed)
        {
            return Result.Failure<IssueReportResponse>(
                new Error("moderation.forbidden", "Only active members of the donor or recipient organization can report a handover issue."));
        }

        var now = timeProvider.GetUtcNow();
        var created = IssueReport.Create(
            actorAccountId,
            reporterOrgId,
            IssueTargetKind.Pickup,
            pickup.OfferId,
            pickup.ClaimId,
            pickup.PickupId,
            targetOrgId,
            request.IssueType,
            request.Description,
            now);

        if (created.IsFailure)
        {
            return Result.Failure<IssueReportResponse>(created.Error);
        }

        var audit = IssueAuditRecord.Create(
            created.Value.Id,
            actorAccountId,
            "HandoverIssueReported",
            null,
            created.Value.Status,
            $"Reported handover issue '{request.IssueType}' for pickup {pickup.PickupId:N}.",
            now);

        var persist = await repository.CreateAsync(created.Value, audit, cancellationToken);
        if (persist.IsFailure)
        {
            return Result.Failure<IssueReportResponse>(persist.Error);
        }

        return Result.Success(ToResponse(created.Value));
    }

    public async Task<Result<IssueReportResponse>> ReportOfferIssueAsync(
        Guid actorAccountId,
        Guid offerId,
        ReportOfferIssueRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (actorAccountId == Guid.Empty || offerId == Guid.Empty)
        {
            return Result.Failure<IssueReportResponse>(
                new Error("moderation.invalid_identifiers", "ActorAccountId and OfferId are required."));
        }

        if (offerReader is null)
        {
            return Result.Failure<IssueReportResponse>(
                new Error("moderation.offer_reader_unavailable", "Offer context reader is not configured."));
        }

        var offer = await offerReader.GetOfferContextAsync(offerId, cancellationToken);
        if (offer is null)
        {
            return Result.Failure<IssueReportResponse>(
                new Error("offers.not_found", "Food offer was not found."));
        }

        if (!offer.IsPubliclyVisible)
        {
            return Result.Failure<IssueReportResponse>(
                new Error("moderation.offer_not_visible", "Only publicly visible offers can be reported."));
        }

        var now = timeProvider.GetUtcNow();

        if (await repository.ExistsOpenReportByReporterForOfferAsync(actorAccountId, offerId, cancellationToken))
        {
            return Result.Failure<IssueReportResponse>(
                new Error("moderation.duplicate_open_report", "You already have an open report for this offer."));
        }

        var recentCount = await repository.CountRecentReportsByReporterAsync(
            actorAccountId,
            now.AddMinutes(-RateLimitWindowMinutes),
            cancellationToken);

        if (recentCount >= MaxReportsPerWindow)
        {
            return Result.Failure<IssueReportResponse>(
                new Error("moderation.rate_limit_exceeded", "Issue reporting rate limit exceeded. Please try again later."));
        }

        var created = IssueReport.Create(
            actorAccountId,
            null,
            IssueTargetKind.Offer,
            offer.OfferId,
            null,
            null,
            offer.DonorOrganizationId,
            request.IssueType,
            request.Description,
            now);

        if (created.IsFailure)
        {
            return Result.Failure<IssueReportResponse>(created.Error);
        }

        var audit = IssueAuditRecord.Create(
            created.Value.Id,
            actorAccountId,
            "OfferIssueReported",
            null,
            created.Value.Status,
            $"Reported offer issue '{request.IssueType}' for offer {offer.OfferId:N}.",
            now);

        var persist = await repository.CreateAsync(created.Value, audit, cancellationToken);
        if (persist.IsFailure)
        {
            return Result.Failure<IssueReportResponse>(persist.Error);
        }

        return Result.Success(ToResponse(created.Value));
    }

    public async Task<Result<IssueReportResponse>> GetIssueByIdAsync(
        Guid actorAccountId,
        Guid issueId,
        bool isAdministrator,
        CancellationToken cancellationToken)
    {
        if (issueId == Guid.Empty)
        {
            return Result.Failure<IssueReportResponse>(
                new Error("moderation.invalid_identifiers", "IssueId is required."));
        }

        var issue = await repository.FindByIdAsync(issueId, cancellationToken);
        if (issue is null)
        {
            return Result.Failure<IssueReportResponse>(
                new Error("moderation.not_found", "Issue report was not found."));
        }

        if (!isAdministrator && issue.ReporterAccountId != actorAccountId)
        {
            return Result.Failure<IssueReportResponse>(
                new Error("moderation.forbidden", "You do not have permission to view this issue report."));
        }

        return Result.Success(ToResponse(issue));
    }

    private async Task<(bool Allowed, Guid? ReporterOrgId, Guid? TargetOrgId)> ResolveHandoverReporterAsync(
        Guid actorAccountId,
        PickupIssueContext pickup,
        CancellationToken cancellationToken)
    {
        if (donorGuard is null && recipientGuard is null)
        {
            return (true, pickup.RecipientOrganizationId, pickup.DonorOrganizationId);
        }

        if (donorGuard is not null)
        {
            var donorAccess = await donorGuard.CheckDraftAccessAsync(pickup.DonorOrganizationId, actorAccountId, cancellationToken);
            if (donorAccess.Status == DonorOfferAccessStatus.Allowed)
            {
                return (true, pickup.DonorOrganizationId, pickup.RecipientOrganizationId);
            }
        }

        if (recipientGuard is not null)
        {
            var recAccess = await recipientGuard.CheckDiscoveryAccessAsync(pickup.RecipientOrganizationId, actorAccountId, cancellationToken);
            if (recAccess.Status == RecipientDiscoveryAccessStatus.Allowed)
            {
                return (true, pickup.RecipientOrganizationId, pickup.DonorOrganizationId);
            }
        }

        return (false, null, null);
    }

    internal static IssueReportResponse ToResponse(IssueReport report)
        => new(
            report.Id,
            report.ReporterAccountId,
            report.ReporterOrganizationId,
            report.TargetKind,
            report.OfferId,
            report.ClaimId,
            report.PickupId,
            report.TargetOrganizationId,
            report.IssueType,
            report.Description,
            report.Status,
            report.ResolutionReason,
            report.ResolvedByAccountId,
            report.ResolvedAtUtc,
            report.CreatedAtUtc);
}
