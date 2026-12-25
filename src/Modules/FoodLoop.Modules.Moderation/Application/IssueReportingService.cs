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

public sealed record IssueEvidenceResponse(
    Guid Id,
    Guid IssueReportId,
    string ContentType,
    long SizeBytes,
    string OriginalFileName,
    DateTimeOffset UploadedAtUtc);

public sealed record IssueEvidenceDownload(
    StoredObjectContent ObjectContent,
    string OriginalFileName);

public sealed record AdminIssueQueueFilter(
    IssueStatus? Status = null,
    IssueType? IssueType = null,
    IssueTargetKind? TargetKind = null,
    int Page = 1,
    int PageSize = 20);

public sealed record PagedIssueQueueResponse(
    IReadOnlyList<IssueReportResponse> Items,
    int TotalCount,
    int Page,
    int PageSize);

public sealed record IssueAuditResponse(
    Guid Id,
    Guid? ActorAccountId,
    string Action,
    IssueStatus? PreviousStatus,
    IssueStatus NewStatus,
    string Summary,
    DateTimeOffset OccurredAtUtc);

public sealed record AdminIssueDetailResponse(
    IssueReportResponse Report,
    IReadOnlyList<IssueEvidenceResponse> Evidences,
    IReadOnlyList<IssueAuditResponse> Audits);

public sealed record TransitionIssueStatusRequest(
    IssueStatus TargetStatus,
    string? Reason = null);

public sealed record HideOfferModerationRequest(string Reason);

public sealed record SuspendOrganizationModerationRequest(string Reason);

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

    Task<Result<IssueEvidenceResponse>> AttachEvidenceAsync(
        Guid actorAccountId,
        Guid issueId,
        bool isAdministrator,
        string fileName,
        string contentType,
        Stream content,
        long sizeBytes,
        CancellationToken cancellationToken);

    Task<Result<IssueEvidenceDownload>> GetEvidenceContentAsync(
        Guid actorAccountId,
        Guid issueId,
        Guid evidenceId,
        bool isAdministrator,
        CancellationToken cancellationToken);

    Task<Result<PagedIssueQueueResponse>> GetAdminQueueAsync(
        AdminIssueQueueFilter filter,
        CancellationToken cancellationToken);

    Task<Result<AdminIssueDetailResponse>> GetAdminIssueDetailAsync(
        Guid issueId,
        CancellationToken cancellationToken);

    Task<Result<IssueReportResponse>> TransitionIssueStatusAsync(
        Guid adminAccountId,
        Guid issueId,
        TransitionIssueStatusRequest request,
        CancellationToken cancellationToken);

    Task<Result<IssueReportResponse>> HideTargetOfferAsync(
        Guid adminAccountId,
        Guid issueId,
        HideOfferModerationRequest request,
        CancellationToken cancellationToken);

    Task<Result<IssueReportResponse>> SuspendTargetOrganizationAsync(
        Guid adminAccountId,
        Guid issueId,
        SuspendOrganizationModerationRequest request,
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
    IOfferIssueContextReader? offerReader = null,
    IPrivateObjectStorage? objectStorage = null,
    IOfferModerationActionService? offerModerationAction = null,
    IOrganizationModerationService? organizationModeration = null) : IIssueReportingService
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

    public async Task<Result<IssueEvidenceResponse>> AttachEvidenceAsync(
        Guid actorAccountId,
        Guid issueId,
        bool isAdministrator,
        string fileName,
        string contentType,
        Stream content,
        long sizeBytes,
        CancellationToken cancellationToken)
    {
        if (issueId == Guid.Empty || actorAccountId == Guid.Empty)
        {
            return Result.Failure<IssueEvidenceResponse>(
                new Error("moderation.invalid_identifiers", "IssueId and ActorAccountId are required."));
        }

        if (objectStorage is null)
        {
            return Result.Failure<IssueEvidenceResponse>(
                new Error("moderation.storage_unavailable", "Private object storage is not configured."));
        }

        var issue = await repository.FindByIdAsync(issueId, cancellationToken);
        if (issue is null)
        {
            return Result.Failure<IssueEvidenceResponse>(
                new Error("moderation.not_found", "Issue report was not found."));
        }

        if (!isAdministrator && issue.ReporterAccountId != actorAccountId)
        {
            return Result.Failure<IssueEvidenceResponse>(
                new Error("moderation.forbidden", "Only the issue reporter or an administrator can attach investigation evidence."));
        }

        if (issue.Status is IssueStatus.Resolved or IssueStatus.Dismissed)
        {
            return Result.Failure<IssueEvidenceResponse>(
                new Error("moderation.invalid_transition", "Evidence cannot be attached to a closed issue report."));
        }

        if (sizeBytes <= 0 || sizeBytes > IssueEvidence.MaxFileSizeBytes)
        {
            return Result.Failure<IssueEvidenceResponse>(
                new Error("moderation.invalid_evidence_file", $"Evidence file must be between 1 byte and {IssueEvidence.MaxFileSizeBytes} bytes."));
        }

        if (string.IsNullOrWhiteSpace(contentType) || !IssueEvidence.AllowedExtensions.TryGetValue(contentType.Trim(), out var extension))
        {
            return Result.Failure<IssueEvidenceResponse>(
                new Error("moderation.invalid_evidence_file", "Unsupported evidence file content type. Allowed: PDF, JPEG, PNG, WebP."));
        }

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();
        if (bytes.Length <= 0 || bytes.Length > IssueEvidence.MaxFileSizeBytes || !IssueEvidence.HasValidMagicBytes(contentType.Trim(), bytes))
        {
            return Result.Failure<IssueEvidenceResponse>(
                new Error("moderation.invalid_evidence_file", "Evidence file signature does not match its declared content type."));
        }

        var evidenceId = Guid.NewGuid();
        var objectKey = $"moderation/issues/{issueId:N}/{evidenceId:N}{extension}";
        buffer.Position = 0;
        var descriptor = await objectStorage.PutPrivateObjectAsync(objectKey, buffer, contentType.Trim(), cancellationToken);

        var now = timeProvider.GetUtcNow();
        var evidence = IssueEvidence.Create(
            evidenceId,
            issue.Id,
            actorAccountId,
            descriptor.ObjectKey,
            descriptor.ContentType,
            descriptor.SizeBytes,
            descriptor.Sha256Hex,
            fileName,
            now);

        var audit = IssueAuditRecord.Create(
            issue.Id,
            actorAccountId,
            "IssueEvidenceAttached",
            issue.Status,
            issue.Status,
            $"Attached private evidence '{evidence.OriginalFileName}' ({evidence.SizeBytes} bytes).",
            now);

        await repository.AddEvidenceAsync(evidence, audit, cancellationToken);

        return Result.Success(new IssueEvidenceResponse(
            evidence.Id,
            evidence.IssueReportId,
            evidence.ContentType,
            evidence.SizeBytes,
            evidence.OriginalFileName,
            evidence.UploadedAtUtc));
    }

    public async Task<Result<IssueEvidenceDownload>> GetEvidenceContentAsync(
        Guid actorAccountId,
        Guid issueId,
        Guid evidenceId,
        bool isAdministrator,
        CancellationToken cancellationToken)
    {
        if (issueId == Guid.Empty || evidenceId == Guid.Empty)
        {
            return Result.Failure<IssueEvidenceDownload>(
                new Error("moderation.invalid_identifiers", "IssueId and EvidenceId are required."));
        }

        if (objectStorage is null)
        {
            return Result.Failure<IssueEvidenceDownload>(
                new Error("moderation.storage_unavailable", "Private object storage is not configured."));
        }

        var issue = await repository.FindByIdAsync(issueId, cancellationToken);
        if (issue is null)
        {
            return Result.Failure<IssueEvidenceDownload>(
                new Error("moderation.not_found", "Issue report was not found."));
        }

        if (!isAdministrator && issue.ReporterAccountId != actorAccountId)
        {
            return Result.Failure<IssueEvidenceDownload>(
                new Error("moderation.forbidden", "Only the issue reporter or an administrator can retrieve private investigation evidence."));
        }

        var evidence = await repository.FindEvidenceByIdAsync(issueId, evidenceId, cancellationToken);
        if (evidence is null)
        {
            return Result.Failure<IssueEvidenceDownload>(
                new Error("moderation.evidence_not_found", "Issue evidence was not found."));
        }

        var stored = await objectStorage.GetPrivateObjectAsync(evidence.ObjectKey, cancellationToken);
        if (stored is null)
        {
            return Result.Failure<IssueEvidenceDownload>(
                new Error("moderation.evidence_not_found", "Issue evidence object was not found in storage."));
        }

        return Result.Success(new IssueEvidenceDownload(stored, evidence.OriginalFileName));
    }

    public async Task<Result<PagedIssueQueueResponse>> GetAdminQueueAsync(
        AdminIssueQueueFilter filter,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var page = filter.Page < 1 ? 1 : filter.Page;
        var pageSize = filter.PageSize is < 1 or > 100 ? 20 : filter.PageSize;

        var (items, totalCount) = await repository.QueryQueueAsync(
            filter.Status,
            filter.IssueType,
            filter.TargetKind,
            page,
            pageSize,
            cancellationToken);

        return Result.Success(new PagedIssueQueueResponse(
            items.Select(ToResponse).ToList(),
            totalCount,
            page,
            pageSize));
    }

    public async Task<Result<AdminIssueDetailResponse>> GetAdminIssueDetailAsync(
        Guid issueId,
        CancellationToken cancellationToken)
    {
        if (issueId == Guid.Empty)
        {
            return Result.Failure<AdminIssueDetailResponse>(
                new Error("moderation.invalid_identifiers", "IssueId is required."));
        }

        var detail = await repository.GetDetailAsync(issueId, cancellationToken);
        if (detail is null)
        {
            return Result.Failure<AdminIssueDetailResponse>(
                new Error("moderation.not_found", "Issue report was not found."));
        }

        var (report, evidences, audits) = detail.Value;
        return Result.Success(new AdminIssueDetailResponse(
            ToResponse(report),
            evidences.Select(e => new IssueEvidenceResponse(
                e.Id, e.IssueReportId, e.ContentType, e.SizeBytes, e.OriginalFileName, e.UploadedAtUtc)).ToList(),
            audits.Select(a => new IssueAuditResponse(
                a.Id, a.ActorAccountId, a.Action, a.PreviousStatus, a.NewStatus, a.Summary, a.OccurredAtUtc)).ToList()));
    }

    public Task<Result<IssueReportResponse>> TransitionIssueStatusAsync(
        Guid adminAccountId,
        Guid issueId,
        TransitionIssueStatusRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (adminAccountId == Guid.Empty || issueId == Guid.Empty)
        {
            return Task.FromResult(Result.Failure<IssueReportResponse>(
                new Error("moderation.invalid_identifiers", "AdminAccountId and IssueId are required.")));
        }

        return repository.ExecuteWithRowLockAsync<IssueReportResponse>(
            issueId,
            (issue, _) =>
            {
                var now = timeProvider.GetUtcNow();
                var prevStatus = issue.Status;
                var transition = issue.TransitionTo(request.TargetStatus, request.Reason, adminAccountId, now);
                if (transition.IsFailure)
                {
                    return Task.FromResult(Result.Failure<(IssueReportResponse, IssueAuditRecord)>(transition.Error));
                }

                var summary = string.IsNullOrWhiteSpace(request.Reason)
                    ? $"Transitioned issue from '{prevStatus}' to '{issue.Status}'."
                    : $"Transitioned issue from '{prevStatus}' to '{issue.Status}': {request.Reason.Trim()}";

                var audit = IssueAuditRecord.Create(
                    issue.Id,
                    adminAccountId,
                    $"IssueTransitionedTo{issue.Status}",
                    prevStatus,
                    issue.Status,
                    summary,
                    now);

                return Task.FromResult(Result.Success((ToResponse(issue), audit)));
            },
            cancellationToken);
    }

    public Task<Result<IssueReportResponse>> HideTargetOfferAsync(
        Guid adminAccountId,
        Guid issueId,
        HideOfferModerationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (adminAccountId == Guid.Empty || issueId == Guid.Empty || string.IsNullOrWhiteSpace(request.Reason))
        {
            return Task.FromResult(Result.Failure<IssueReportResponse>(
                new Error("moderation.invalid_request", "AdminAccountId, IssueId, and Reason are required.")));
        }

        if (offerModerationAction is null)
        {
            return Task.FromResult(Result.Failure<IssueReportResponse>(
                new Error("moderation.offer_action_unavailable", "Offer moderation action service is not configured.")));
        }

        return repository.ExecuteWithRowLockAsync<IssueReportResponse>(
            issueId,
            async (issue, ct) =>
            {
                if (!issue.OfferId.HasValue)
                {
                    return Result.Failure<(IssueReportResponse, IssueAuditRecord)>(
                        new Error("moderation.offer_linkage_required", "Issue report is not linked to an offer."));
                }

                var now = timeProvider.GetUtcNow();
                var hideResult = await offerModerationAction.HideOfferByModerationAsync(
                    issue.OfferId.Value,
                    request.Reason,
                    adminAccountId,
                    now,
                    ct);

                if (hideResult.IsFailure)
                {
                    return Result.Failure<(IssueReportResponse, IssueAuditRecord)>(hideResult.Error);
                }

                var prevStatus = issue.Status;
                if (issue.Status is IssueStatus.Open or IssueStatus.UnderReview)
                {
                    var transition = issue.TransitionTo(IssueStatus.ActionTaken, request.Reason, adminAccountId, now);
                    if (transition.IsFailure)
                    {
                        return Result.Failure<(IssueReportResponse, IssueAuditRecord)>(transition.Error);
                    }
                }

                var audit = IssueAuditRecord.Create(
                    issue.Id,
                    adminAccountId,
                    "OfferHiddenByModeration",
                    prevStatus,
                    issue.Status,
                    $"Removed offer {issue.OfferId.Value:N} by moderation: {request.Reason.Trim()}",
                    now);

                return Result.Success((ToResponse(issue), audit));
            },
            cancellationToken);
    }

    public Task<Result<IssueReportResponse>> SuspendTargetOrganizationAsync(
        Guid adminAccountId,
        Guid issueId,
        SuspendOrganizationModerationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (adminAccountId == Guid.Empty || issueId == Guid.Empty || string.IsNullOrWhiteSpace(request.Reason))
        {
            return Task.FromResult(Result.Failure<IssueReportResponse>(
                new Error("moderation.invalid_request", "AdminAccountId, IssueId, and Reason are required.")));
        }

        if (organizationModeration is null)
        {
            return Task.FromResult(Result.Failure<IssueReportResponse>(
                new Error("moderation.organization_action_unavailable", "Organization moderation service is not configured.")));
        }

        return repository.ExecuteWithRowLockAsync<IssueReportResponse>(
            issueId,
            async (issue, ct) =>
            {
                if (!issue.TargetOrganizationId.HasValue)
                {
                    return Result.Failure<(IssueReportResponse, IssueAuditRecord)>(
                        new Error("moderation.organization_linkage_required", "Issue report is not linked to a target organization."));
                }

                var suspendResult = await organizationModeration.SuspendOrganizationByModerationAsync(
                    issue.TargetOrganizationId.Value,
                    request.Reason,
                    adminAccountId,
                    ct);

                if (suspendResult.IsFailure)
                {
                    return Result.Failure<(IssueReportResponse, IssueAuditRecord)>(suspendResult.Error);
                }

                var now = timeProvider.GetUtcNow();
                var prevStatus = issue.Status;
                if (issue.Status is IssueStatus.Open or IssueStatus.UnderReview)
                {
                    var transition = issue.TransitionTo(IssueStatus.ActionTaken, request.Reason, adminAccountId, now);
                    if (transition.IsFailure)
                    {
                        return Result.Failure<(IssueReportResponse, IssueAuditRecord)>(transition.Error);
                    }
                }

                var audit = IssueAuditRecord.Create(
                    issue.Id,
                    adminAccountId,
                    "OrganizationSuspendedByModeration",
                    prevStatus,
                    issue.Status,
                    $"Suspended organization {issue.TargetOrganizationId.Value:N} by moderation: {request.Reason.Trim()}",
                    now);

                return Result.Success((ToResponse(issue), audit));
            },
            cancellationToken);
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
