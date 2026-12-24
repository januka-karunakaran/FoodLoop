using FoodLoop.SharedKernel;

namespace FoodLoop.Modules.Claims.Domain;

/// <summary>
/// Enforces valid claim lifecycle state transitions and terminal state immutability.
/// </summary>
public static class ClaimLifecycleStateMachine
{
    private static readonly IReadOnlyDictionary<ClaimStatus, IReadOnlySet<ClaimStatus>> AllowedTransitions =
        new Dictionary<ClaimStatus, IReadOnlySet<ClaimStatus>>
        {
            [ClaimStatus.Reserved] = new HashSet<ClaimStatus>
            {
                ClaimStatus.Accepted,
                ClaimStatus.Rejected,
                ClaimStatus.PickupInProgress,
                ClaimStatus.Collected,
                ClaimStatus.CancelledByRecipient,
                ClaimStatus.CancelledByDonor,
                ClaimStatus.Expired
            },
            [ClaimStatus.Accepted] = new HashSet<ClaimStatus>
            {
                ClaimStatus.PickupInProgress,
                ClaimStatus.Collected,
                ClaimStatus.CancelledByRecipient,
                ClaimStatus.CancelledByDonor,
                ClaimStatus.Expired
            },
            [ClaimStatus.Rejected] = new HashSet<ClaimStatus>(),
            [ClaimStatus.PickupInProgress] = new HashSet<ClaimStatus>
            {
                ClaimStatus.Collected,
                ClaimStatus.CancelledByRecipient,
                ClaimStatus.CancelledByDonor,
                ClaimStatus.Expired
            },
            [ClaimStatus.Collected] = new HashSet<ClaimStatus>(),
            [ClaimStatus.CancelledByRecipient] = new HashSet<ClaimStatus>(),
            [ClaimStatus.CancelledByDonor] = new HashSet<ClaimStatus>(),
            [ClaimStatus.Expired] = new HashSet<ClaimStatus>()
        };

    public static bool CanTransition(ClaimStatus from, ClaimStatus to)
        => AllowedTransitions.TryGetValue(from, out var allowed) && allowed.Contains(to);

    public static Result EnsureCanTransition(ClaimStatus from, ClaimStatus to)
    {
        if (CanTransition(from, to))
        {
            return Result.Success();
        }

        return Result.Failure(new Error(
            "claims.invalid_transition",
            $"Claim cannot transition from '{from}' to '{to}'."));
    }
}
