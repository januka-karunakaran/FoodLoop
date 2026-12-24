using FoodLoop.SharedKernel;

namespace FoodLoop.Modules.Claims.Domain;

public enum ClaimStatus
{
    Reserved = 1,
    PickupInProgress = 2,
    Collected = 3,
    CancelledByRecipient = 4,
    CancelledByDonor = 5,
    Expired = 6,
    Accepted = 7,
    Rejected = 8
}

/// <summary>
/// Represents a recipient organization's claim against a surplus food offer with explicit deadlines and audit fields.
/// </summary>
public sealed class Claim
{
    public const int QuantityScale = 3;
    public const int MaxUnitCodeLength = 64;
    public const int MaxIdempotencyKeyLength = 128;
    public const int MaxFingerprintLength = 64;
    public const int MaxCancellationReasonLength = 500;

    public Guid Id { get; private set; }
    public Guid OfferId { get; private set; }
    public Guid DonorOrganizationId { get; private set; }
    public Guid RecipientOrganizationId { get; private set; }
    public Guid ClaimedByAccountId { get; private set; }
    public ClaimStatus Status { get; private set; }
    public decimal ClaimedQuantity { get; private set; }
    public string UnitCode { get; private set; } = string.Empty;
    public DateTimeOffset PickupDeadlineUtc { get; private set; }
    public DateTimeOffset HoldExpiresAtUtc { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public string? PayloadFingerprint { get; private set; }
    public string? CancellationReason { get; private set; }
    public DateTimeOffset? CancelledAtUtc { get; private set; }
    public DateTimeOffset? AcceptedAtUtc { get; private set; }
    public string? RejectionReason { get; private set; }
    public DateTimeOffset? RejectedAtUtc { get; private set; }
    public DateTimeOffset? CollectedAtUtc { get; private set; }
    public long ConcurrencyVersion { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public Guid CreatedByAccountId { get; private set; }
    public Guid UpdatedByAccountId { get; private set; }

    private Claim()
    {
    }

    public static Claim CreateReserved(
        Guid offerId,
        Guid donorOrganizationId,
        Guid recipientOrganizationId,
        Guid claimedByAccountId,
        decimal claimedQuantity,
        string unitCode,
        DateTimeOffset pickupDeadlineUtc,
        DateTimeOffset holdExpiresAtUtc,
        string? idempotencyKey,
        string? payloadFingerprint,
        DateTimeOffset utcNow)
    {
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

        if (claimedByAccountId == Guid.Empty)
        {
            throw new ArgumentException("ClaimedByAccountId is required.", nameof(claimedByAccountId));
        }

        if (claimedQuantity <= 0m || decimal.Round(claimedQuantity, QuantityScale) != claimedQuantity)
        {
            throw new ArgumentOutOfRangeException(nameof(claimedQuantity), "Claimed quantity must be positive with at most 3 decimal places.");
        }

        if (string.IsNullOrWhiteSpace(unitCode))
        {
            throw new ArgumentException("UnitCode is required.", nameof(unitCode));
        }

        if (holdExpiresAtUtc > pickupDeadlineUtc)
        {
            throw new ArgumentException("Hold expiry cannot exceed pickup deadline.", nameof(holdExpiresAtUtc));
        }

        if (holdExpiresAtUtc <= utcNow)
        {
            throw new ArgumentException("Hold expiry must be in the future.", nameof(holdExpiresAtUtc));
        }

        return new Claim
        {
            Id = Guid.NewGuid(),
            OfferId = offerId,
            DonorOrganizationId = donorOrganizationId,
            RecipientOrganizationId = recipientOrganizationId,
            ClaimedByAccountId = claimedByAccountId,
            Status = ClaimStatus.Reserved,
            ClaimedQuantity = claimedQuantity,
            UnitCode = unitCode.Trim(),
            PickupDeadlineUtc = pickupDeadlineUtc,
            HoldExpiresAtUtc = holdExpiresAtUtc,
            IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim(),
            PayloadFingerprint = string.IsNullOrWhiteSpace(payloadFingerprint) ? null : payloadFingerprint.Trim(),
            ConcurrencyVersion = 1,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow,
            CreatedByAccountId = claimedByAccountId,
            UpdatedByAccountId = claimedByAccountId
        };
    }

    public void Touch(Guid actorAccountId, DateTimeOffset utcNow)
    {
        UpdatedByAccountId = actorAccountId;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
    }

    public Result Accept(InventoryReservation reservation, Guid actorAccountId, DateTimeOffset utcNow)
    {
        var result = AcceptWithPartial(reservation, actorAccountId, utcNow, null);
        return result.IsSuccess ? Result.Success() : Result.Failure(result.Error);
    }

    public Result<decimal> AcceptWithPartial(
        InventoryReservation reservation,
        Guid actorAccountId,
        DateTimeOffset utcNow,
        decimal? approvedQuantity)
    {
        var check = ClaimLifecycleStateMachine.EnsureCanTransition(Status, ClaimStatus.Accepted);
        if (check.IsFailure)
        {
            return Result.Failure<decimal>(check.Error);
        }

        if (reservation.Status != ReservationStatus.Active)
        {
            return Result.Failure<decimal>(new Error("claims.reservation_not_active", "Reservation is not active."));
        }

        var excessQuantity = 0m;
        if (approvedQuantity.HasValue)
        {
            var qty = approvedQuantity.Value;
            if (qty <= 0m || decimal.Round(qty, QuantityScale) != qty)
            {
                return Result.Failure<decimal>(new Error(
                    "claims.invalid_quantity",
                    "Approved quantity must be positive with at most 3 decimal places."));
            }

            if (qty > ClaimedQuantity)
            {
                return Result.Failure<decimal>(new Error(
                    "claims.approved_quantity_exceeds_claimed",
                    $"Approved quantity {qty} cannot exceed claimed quantity {ClaimedQuantity}."));
            }

            excessQuantity = ClaimedQuantity - qty;
            if (excessQuantity > 0m)
            {
                ClaimedQuantity = qty;
                reservation.ReduceReservedQuantity(qty, utcNow);
            }
        }

        SetStatus(ClaimStatus.Accepted, actorAccountId, utcNow);
        return Result.Success(excessQuantity);
    }

    public Result Reject(InventoryReservation reservation, string reason, Guid actorAccountId, DateTimeOffset utcNow)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > MaxCancellationReasonLength)
        {
            return Result.Failure(new Error(
                "claims.invalid_reason",
                $"Rejection reason is required and must not exceed {MaxCancellationReasonLength} characters."));
        }

        var check = ClaimLifecycleStateMachine.EnsureCanTransition(Status, ClaimStatus.Rejected);
        if (check.IsFailure)
        {
            return check;
        }

        if (reservation.Status != ReservationStatus.Active)
        {
            return Result.Failure(new Error("claims.reservation_not_active", "Reservation is not active."));
        }

        SetStatus(ClaimStatus.Rejected, actorAccountId, utcNow, reason);
        reservation.MarkReleased(utcNow);
        return Result.Success();
    }

    public Result StartPickup(InventoryReservation reservation, Guid actorAccountId, DateTimeOffset utcNow)
    {
        var check = ClaimLifecycleStateMachine.EnsureCanTransition(Status, ClaimStatus.PickupInProgress);
        if (check.IsFailure)
        {
            return check;
        }

        if (reservation.Status != ReservationStatus.Active)
        {
            return Result.Failure(new Error("claims.reservation_not_active", "Reservation is not active."));
        }

        SetStatus(ClaimStatus.PickupInProgress, actorAccountId, utcNow);
        return Result.Success();
    }

    public Result MarkCollected(InventoryReservation reservation, Guid actorAccountId, DateTimeOffset utcNow)
    {
        var check = ClaimLifecycleStateMachine.EnsureCanTransition(Status, ClaimStatus.Collected);
        if (check.IsFailure)
        {
            return check;
        }

        if (reservation.Status != ReservationStatus.Active)
        {
            return Result.Failure(new Error("claims.reservation_not_active", "Reservation is not active."));
        }

        SetStatus(ClaimStatus.Collected, actorAccountId, utcNow);
        reservation.MarkConsumed(utcNow);
        return Result.Success();
    }

    public Result Cancel(InventoryReservation reservation, bool byDonor, string reason, Guid actorAccountId, DateTimeOffset utcNow)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > MaxCancellationReasonLength)
        {
            return Result.Failure(new Error(
                "claims.invalid_reason",
                $"Cancellation reason is required and must not exceed {MaxCancellationReasonLength} characters."));
        }

        var target = byDonor ? ClaimStatus.CancelledByDonor : ClaimStatus.CancelledByRecipient;
        var check = ClaimLifecycleStateMachine.EnsureCanTransition(Status, target);
        if (check.IsFailure)
        {
            return check;
        }

        SetStatus(target, actorAccountId, utcNow, reason);
        reservation.MarkReleased(utcNow);
        return Result.Success();
    }

    public Result MarkExpired(InventoryReservation reservation, Guid actorAccountId, DateTimeOffset utcNow)
    {
        var check = ClaimLifecycleStateMachine.EnsureCanTransition(Status, ClaimStatus.Expired);
        if (check.IsFailure)
        {
            return check;
        }

        SetStatus(ClaimStatus.Expired, actorAccountId, utcNow);
        reservation.MarkExpired(utcNow);
        return Result.Success();
    }

    internal void SetStatus(ClaimStatus newStatus, Guid actorAccountId, DateTimeOffset utcNow, string? reason = null)
    {
        Status = newStatus;
        if (newStatus is ClaimStatus.CancelledByRecipient or ClaimStatus.CancelledByDonor)
        {
            CancellationReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
            CancelledAtUtc = utcNow;
        }
        else if (newStatus == ClaimStatus.Accepted)
        {
            AcceptedAtUtc = utcNow;
        }
        else if (newStatus == ClaimStatus.Rejected)
        {
            RejectionReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
            RejectedAtUtc = utcNow;
        }
        else if (newStatus == ClaimStatus.Collected)
        {
            CollectedAtUtc = utcNow;
        }

        Touch(actorAccountId, utcNow);
    }
}
