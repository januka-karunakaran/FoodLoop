using FoodLoop.SharedKernel;

namespace FoodLoop.Modules.Moderation.Domain;

/// <summary>
/// Represents a moderation or handover issue report linked to an offer, claim, pickup, or organization.
/// </summary>
public sealed class IssueReport
{
    public const int MaxDescriptionLength = 2000;
    public const int MaxResolutionReasonLength = 1000;

    public Guid Id { get; private set; }
    public Guid ReporterAccountId { get; private set; }
    public Guid? ReporterOrganizationId { get; private set; }
    public IssueTargetKind TargetKind { get; private set; }
    public Guid? OfferId { get; private set; }
    public Guid? ClaimId { get; private set; }
    public Guid? PickupId { get; private set; }
    public Guid? TargetOrganizationId { get; private set; }
    public IssueType IssueType { get; private set; }
    public string Description { get; private set; } = string.Empty;
    public IssueStatus Status { get; private set; }
    public string? ResolutionReason { get; private set; }
    public Guid? ResolvedByAccountId { get; private set; }
    public DateTimeOffset? ResolvedAtUtc { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public long ConcurrencyVersion { get; private set; }

    private IssueReport()
    {
    }

    public static Result<IssueReport> Create(
        Guid reporterAccountId,
        Guid? reporterOrganizationId,
        IssueTargetKind targetKind,
        Guid? offerId,
        Guid? claimId,
        Guid? pickupId,
        Guid? targetOrganizationId,
        IssueType issueType,
        string description,
        DateTimeOffset utcNow)
    {
        if (reporterAccountId == Guid.Empty)
        {
            return Result.Failure<IssueReport>(new Error("moderation.invalid_reporter", "ReporterAccountId is required."));
        }

        if (!Enum.IsDefined(issueType))
        {
            return Result.Failure<IssueReport>(new Error("moderation.invalid_issue_type", "Issue type is not recognized."));
        }

        if (!Enum.IsDefined(targetKind))
        {
            return Result.Failure<IssueReport>(new Error("moderation.invalid_target_kind", "Target kind is not recognized."));
        }

        if (string.IsNullOrWhiteSpace(description))
        {
            return Result.Failure<IssueReport>(new Error("moderation.invalid_description", "Issue description is required."));
        }

        var trimmedDescription = description.Trim();
        if (trimmedDescription.Length > MaxDescriptionLength)
        {
            return Result.Failure<IssueReport>(new Error(
                "moderation.invalid_description",
                $"Issue description cannot exceed {MaxDescriptionLength} characters."));
        }

        var linkageError = ValidateLinkage(targetKind, offerId, claimId, pickupId, targetOrganizationId, issueType);
        if (linkageError is not null)
        {
            return Result.Failure<IssueReport>(linkageError);
        }

        return Result.Success(new IssueReport
        {
            Id = Guid.NewGuid(),
            ReporterAccountId = reporterAccountId,
            ReporterOrganizationId = reporterOrganizationId == Guid.Empty ? null : reporterOrganizationId,
            TargetKind = targetKind,
            OfferId = offerId == Guid.Empty ? null : offerId,
            ClaimId = claimId == Guid.Empty ? null : claimId,
            PickupId = pickupId == Guid.Empty ? null : pickupId,
            TargetOrganizationId = targetOrganizationId == Guid.Empty ? null : targetOrganizationId,
            IssueType = issueType,
            Description = trimmedDescription,
            Status = IssueStatus.Open,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow,
            ConcurrencyVersion = 1
        });
    }

    public Result TransitionTo(
        IssueStatus targetStatus,
        string? reason,
        Guid actorAccountId,
        DateTimeOffset utcNow)
    {
        var check = IssueModerationStateMachine.EnsureCanTransition(Status, targetStatus);
        if (check.IsFailure)
        {
            return check;
        }

        if (targetStatus is IssueStatus.ActionTaken or IssueStatus.Resolved or IssueStatus.Dismissed)
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                return Result.Failure(new Error(
                    "moderation.resolution_reason_required",
                    $"A reason is required when transitioning an issue to '{targetStatus}'."));
            }

            var trimmed = reason.Trim();
            if (trimmed.Length > MaxResolutionReasonLength)
            {
                return Result.Failure(new Error(
                    "moderation.invalid_reason",
                    $"Resolution reason cannot exceed {MaxResolutionReasonLength} characters."));
            }

            ResolutionReason = trimmed;
            ResolvedByAccountId = actorAccountId;
            if (targetStatus is IssueStatus.Resolved or IssueStatus.Dismissed)
            {
                ResolvedAtUtc = utcNow;
            }
        }

        Status = targetStatus;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
        return Result.Success();
    }

    private static Error? ValidateLinkage(
        IssueTargetKind targetKind,
        Guid? offerId,
        Guid? claimId,
        Guid? pickupId,
        Guid? targetOrganizationId,
        IssueType issueType)
    {
        var hasOffer = offerId.HasValue && offerId.Value != Guid.Empty;
        var hasClaim = claimId.HasValue && claimId.Value != Guid.Empty;
        var hasPickup = pickupId.HasValue && pickupId.Value != Guid.Empty;
        var hasOrg = targetOrganizationId.HasValue && targetOrganizationId.Value != Guid.Empty;

        var targetValid = targetKind switch
        {
            IssueTargetKind.Offer => hasOffer && !hasClaim && !hasPickup,
            IssueTargetKind.Claim => hasClaim && !hasPickup,
            IssueTargetKind.Pickup => hasPickup,
            IssueTargetKind.Organization => hasOrg && !hasOffer && !hasClaim && !hasPickup,
            _ => false
        };

        if (!targetValid)
        {
            return new Error(
                "moderation.invalid_target_linkage",
                $"Target linkage is invalid for target kind '{targetKind}'.");
        }

        if (issueType is IssueType.NoShow or IssueType.QuantityMismatch or IssueType.PackagingDamage
            && targetKind is not (IssueTargetKind.Pickup or IssueTargetKind.Claim))
        {
            return new Error(
                "moderation.handover_linkage_required",
                $"Issue type '{issueType}' must be linked to a Pickup or Claim.");
        }

        return null;
    }
}
