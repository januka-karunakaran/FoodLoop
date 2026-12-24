using FoodLoop.SharedKernel;

namespace FoodLoop.Modules.Pickup.Domain;

/// <summary>
/// Represents a scheduled pickup and handover lifecycle linked 1:1 to an accepted claim.
/// </summary>
public sealed class PickupCollection
{
    public const int QuantityScale = 3;
    public const int MaxUnitCodeLength = 64;
    public const int MaxReasonLength = 500;
    public const int MaxCodeHashLength = 128;
    public const int MaxCodeAttempts = 5;
    public const int CodeLockoutMinutes = 15;
    public const int DefaultCodeTtlMinutes = 120;

    public Guid Id { get; private set; }
    public Guid ClaimId { get; private set; }
    public Guid OfferId { get; private set; }
    public Guid DonorOrganizationId { get; private set; }
    public Guid RecipientOrganizationId { get; private set; }
    public PickupStatus Status { get; private set; }
    public decimal ExpectedQuantity { get; private set; }
    public decimal? ActualCollectedQuantity { get; private set; }
    public string UnitCode { get; private set; } = string.Empty;
    public DateTimeOffset ScheduledStartUtc { get; private set; }
    public DateTimeOffset ScheduledEndUtc { get; private set; }
    public Guid? AssignedCollectorAccountId { get; private set; }
    public DateTimeOffset? AssignedAtUtc { get; private set; }
    public DateTimeOffset? EnRouteAtUtc { get; private set; }
    public DateTimeOffset? ArrivedAtUtc { get; private set; }
    public DateTimeOffset? CompletedAtUtc { get; private set; }
    public DateTimeOffset? CancelledAtUtc { get; private set; }
    public string? CancellationReason { get; private set; }
    public string? PartialCollectionReason { get; private set; }
    public string? PickupCodeHash { get; private set; }
    public DateTimeOffset? PickupCodeExpiresAtUtc { get; private set; }
    public int CodeFailedAttempts { get; private set; }
    public DateTimeOffset? CodeLockedUntilUtc { get; private set; }
    public DateTimeOffset? DonorConfirmedAtUtc { get; private set; }
    public DateTimeOffset? RecipientConfirmedAtUtc { get; private set; }
    public long ConcurrencyVersion { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    private PickupCollection()
    {
    }

    public static PickupCollection CreateScheduled(
        Guid claimId,
        Guid offerId,
        Guid donorOrganizationId,
        Guid recipientOrganizationId,
        decimal expectedQuantity,
        string unitCode,
        DateTimeOffset scheduledStartUtc,
        DateTimeOffset scheduledEndUtc,
        DateTimeOffset utcNow)
    {
        if (claimId == Guid.Empty)
        {
            throw new ArgumentException("ClaimId is required.", nameof(claimId));
        }

        if (offerId == Guid.Empty)
        {
            throw new ArgumentException("OfferId is required.", nameof(offerId));
        }

        if (donorOrganizationId == Guid.Empty)
        {
            throw new ArgumentException("DonorOrganizationId is required.", nameof(donorOrganizationId));
        }

        if (recipientOrganizationId == Guid.Empty)
        {
            throw new ArgumentException("RecipientOrganizationId is required.", nameof(recipientOrganizationId));
        }

        if (expectedQuantity <= 0m || decimal.Round(expectedQuantity, QuantityScale) != expectedQuantity)
        {
            throw new ArgumentOutOfRangeException(nameof(expectedQuantity), "Expected quantity must be positive with at most 3 decimal places.");
        }

        if (string.IsNullOrWhiteSpace(unitCode))
        {
            throw new ArgumentException("UnitCode is required.", nameof(unitCode));
        }

        if (scheduledEndUtc <= scheduledStartUtc)
        {
            throw new ArgumentException("Scheduled end must be after scheduled start.", nameof(scheduledEndUtc));
        }

        return new PickupCollection
        {
            Id = Guid.NewGuid(),
            ClaimId = claimId,
            OfferId = offerId,
            DonorOrganizationId = donorOrganizationId,
            RecipientOrganizationId = recipientOrganizationId,
            Status = PickupStatus.Scheduled,
            ExpectedQuantity = expectedQuantity,
            UnitCode = unitCode.Trim(),
            ScheduledStartUtc = scheduledStartUtc,
            ScheduledEndUtc = scheduledEndUtc,
            ConcurrencyVersion = 1,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
    }

    public Result AssignCollector(Guid collectorAccountId, DateTimeOffset utcNow)
    {
        if (collectorAccountId == Guid.Empty)
        {
            return Result.Failure(new Error("pickup.invalid_identifiers", "CollectorAccountId is required."));
        }

        if (Status is not (PickupStatus.Scheduled or PickupStatus.CollectorAssigned))
        {
            return Result.Failure(new Error(
                "pickup.invalid_transition",
                $"Collector cannot be assigned when pickup is in '{Status}' status."));
        }

        AssignedCollectorAccountId = collectorAccountId;
        AssignedAtUtc = utcNow;
        Status = PickupStatus.CollectorAssigned;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
        return Result.Success();
    }

    public Result IssuePickupCode(string codeHash, DateTimeOffset expiresAtUtc, DateTimeOffset utcNow)
    {
        if (string.IsNullOrWhiteSpace(codeHash))
        {
            return Result.Failure(new Error("pickup.invalid_code_hash", "Code hash is required."));
        }

        if (Status is PickupStatus.Completed or PickupStatus.Cancelled or PickupStatus.Expired)
        {
            return Result.Failure(new Error(
                "pickup.invalid_transition",
                $"Cannot issue pickup code when pickup is in '{Status}' status."));
        }

        if (expiresAtUtc <= utcNow)
        {
            return Result.Failure(new Error("pickup.invalid_window", "Pickup code expiry must be in the future."));
        }

        PickupCodeHash = codeHash;
        PickupCodeExpiresAtUtc = expiresAtUtc;
        CodeFailedAttempts = 0;
        CodeLockedUntilUtc = null;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
        return Result.Success();
    }

    public Result VerifyPickupCodeHash(string presentedCodeHash, Func<string, string, bool> fixedTimeEquals, DateTimeOffset utcNow)
    {
        if (string.IsNullOrWhiteSpace(PickupCodeHash))
        {
            return Result.Failure(new Error("pickup.code_not_issued", "No active pickup code is available."));
        }

        if (CodeLockedUntilUtc.HasValue && CodeLockedUntilUtc.Value > utcNow)
        {
            return Result.Failure(new Error(
                "pickup.code_locked",
                "Too many failed pickup code attempts. Try again later."));
        }

        if (!PickupCodeExpiresAtUtc.HasValue || utcNow >= PickupCodeExpiresAtUtc.Value)
        {
            return Result.Failure(new Error("pickup.code_expired", "Pickup code has expired."));
        }

        if (string.IsNullOrWhiteSpace(presentedCodeHash) || !fixedTimeEquals(PickupCodeHash, presentedCodeHash))
        {
            CodeFailedAttempts++;
            UpdatedAtUtc = utcNow;
            ConcurrencyVersion++;

            if (CodeFailedAttempts >= MaxCodeAttempts)
            {
                CodeLockedUntilUtc = utcNow.AddMinutes(CodeLockoutMinutes);
                return Result.Failure(new Error(
                    "pickup.code_locked",
                    "Too many failed pickup code attempts. Pickup code verification is temporarily locked."));
            }

            return Result.Failure(new Error("pickup.invalid_code", "Invalid pickup code."));
        }

        // One-time consumption: clear hash after successful verification
        PickupCodeHash = null;
        PickupCodeExpiresAtUtc = null;
        CodeFailedAttempts = 0;
        CodeLockedUntilUtc = null;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
        return Result.Success();
    }

    public Result MarkEnRoute(DateTimeOffset utcNow)
    {
        if (Status != PickupStatus.CollectorAssigned)
        {
            return Result.Failure(new Error(
                "pickup.invalid_transition",
                $"Pickup must be in '{PickupStatus.CollectorAssigned}' status before marking En Route (current: '{Status}')."));
        }

        Status = PickupStatus.EnRoute;
        EnRouteAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
        return Result.Success();
    }

    public Result MarkArrived(DateTimeOffset utcNow)
    {
        if (Status != PickupStatus.EnRoute)
        {
            return Result.Failure(new Error(
                "pickup.invalid_transition",
                $"Pickup must be in '{PickupStatus.EnRoute}' status before marking Arrived (current: '{Status}')."));
        }

        Status = PickupStatus.Arrived;
        ArrivedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
        return Result.Success();
    }

    public Result RescheduleWindow(DateTimeOffset scheduledStartUtc, DateTimeOffset scheduledEndUtc, DateTimeOffset utcNow)
    {
        if (Status is not (PickupStatus.Scheduled or PickupStatus.CollectorAssigned or PickupStatus.EnRoute))
        {
            return Result.Failure(new Error(
                "pickup.reschedule_not_allowed",
                $"Pickup window cannot be rescheduled in '{Status}' status."));
        }

        if (scheduledEndUtc <= scheduledStartUtc)
        {
            return Result.Failure(new Error(
                "pickup.invalid_window",
                "Pickup window end must be after start."));
        }

        ScheduledStartUtc = scheduledStartUtc;
        ScheduledEndUtc = scheduledEndUtc;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
        return Result.Success();
    }

    public Result TransitionTo(PickupStatus target, DateTimeOffset utcNow)
    {
        var check = PickupLifecycleStateMachine.EnsureCanTransition(Status, target);
        if (check.IsFailure)
        {
            return check;
        }

        Status = target;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
        return Result.Success();
    }

    public Result ConfirmHandoverByDonor(DateTimeOffset utcNow)
    {
        if (Status is PickupStatus.Completed or PickupStatus.Cancelled or PickupStatus.Expired)
        {
            return Result.Failure(new Error(
                "pickup.invalid_transition",
                $"Donor handover cannot be confirmed when pickup is in '{Status}' status."));
        }

        if (DonorConfirmedAtUtc.HasValue)
        {
            return Result.Failure(new Error(
                "pickup.already_confirmed",
                "Donor handover confirmation has already been recorded."));
        }

        DonorConfirmedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
        return Result.Success();
    }

    public Result ConfirmHandoverByRecipient(DateTimeOffset utcNow)
    {
        if (Status is PickupStatus.Completed or PickupStatus.Cancelled or PickupStatus.Expired)
        {
            return Result.Failure(new Error(
                "pickup.invalid_transition",
                $"Recipient handover cannot be confirmed when pickup is in '{Status}' status."));
        }

        if (RecipientConfirmedAtUtc.HasValue)
        {
            return Result.Failure(new Error(
                "pickup.already_confirmed",
                "Recipient handover confirmation has already been recorded."));
        }

        RecipientConfirmedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
        return Result.Success();
    }

    public Result RecordCollectedQuantity(
        decimal actualCollectedQuantity,
        string? partialCollectionReason,
        DateTimeOffset utcNow)
    {
        if (Status is PickupStatus.Completed or PickupStatus.Cancelled or PickupStatus.Expired)
        {
            return Result.Failure(new Error(
                "pickup.invalid_transition",
                $"Collected quantity cannot be recorded when pickup is in '{Status}' status."));
        }

        if (actualCollectedQuantity <= 0m || decimal.Round(actualCollectedQuantity, QuantityScale) != actualCollectedQuantity)
        {
            return Result.Failure(new Error(
                "pickup.invalid_quantity",
                "Actual collected quantity must be positive with at most 3 decimal places."));
        }

        if (actualCollectedQuantity > ExpectedQuantity)
        {
            return Result.Failure(new Error(
                "pickup.over_collection",
                $"Actual collected quantity ({actualCollectedQuantity}) cannot exceed expected quantity ({ExpectedQuantity})."));
        }

        if (actualCollectedQuantity < ExpectedQuantity)
        {
            if (string.IsNullOrWhiteSpace(partialCollectionReason))
            {
                return Result.Failure(new Error(
                    "pickup.partial_reason_required",
                    "A partial collection reason is required when collected quantity is less than expected quantity."));
            }

            var trimmed = partialCollectionReason.Trim();
            if (trimmed.Length > MaxReasonLength)
            {
                return Result.Failure(new Error(
                    "pickup.invalid_reason",
                    $"Partial collection reason cannot exceed {MaxReasonLength} characters."));
            }

            PartialCollectionReason = trimmed;
        }
        else
        {
            PartialCollectionReason = null;
        }

        ActualCollectedQuantity = actualCollectedQuantity;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
        return Result.Success();
    }

    public Result CompleteHandover(DateTimeOffset utcNow)
    {
        if (Status is PickupStatus.Completed or PickupStatus.Cancelled or PickupStatus.Expired)
        {
            return Result.Failure(new Error(
                "pickup.invalid_transition",
                $"Pickup handover cannot be completed when pickup is in '{Status}' status."));
        }

        if (!DonorConfirmedAtUtc.HasValue || !RecipientConfirmedAtUtc.HasValue)
        {
            return Result.Failure(new Error(
                "pickup.dual_confirmation_required",
                "Both donor and recipient must confirm handover before completing pickup."));
        }

        ActualCollectedQuantity ??= ExpectedQuantity;
        Status = PickupStatus.Completed;
        CompletedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
        return Result.Success();
    }
}
