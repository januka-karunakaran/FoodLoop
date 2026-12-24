using FoodLoop.SharedKernel;

namespace FoodLoop.Modules.Pickup.Domain;

public enum PickupStatus
{
    Scheduled = 1,
    CollectorAssigned = 2,
    EnRoute = 3,
    Arrived = 4,
    Completed = 5,
    Cancelled = 6,
    Expired = 7
}

/// <summary>
/// Enforces valid pickup collection lifecycle transitions and terminal state immutability.
/// </summary>
public static class PickupLifecycleStateMachine
{
    private static readonly IReadOnlyDictionary<PickupStatus, IReadOnlySet<PickupStatus>> AllowedTransitions =
        new Dictionary<PickupStatus, IReadOnlySet<PickupStatus>>
        {
            [PickupStatus.Scheduled] = new HashSet<PickupStatus>
            {
                PickupStatus.CollectorAssigned,
                PickupStatus.EnRoute,
                PickupStatus.Arrived,
                PickupStatus.Completed,
                PickupStatus.Cancelled,
                PickupStatus.Expired
            },
            [PickupStatus.CollectorAssigned] = new HashSet<PickupStatus>
            {
                PickupStatus.EnRoute,
                PickupStatus.Arrived,
                PickupStatus.Completed,
                PickupStatus.Cancelled,
                PickupStatus.Expired
            },
            [PickupStatus.EnRoute] = new HashSet<PickupStatus>
            {
                PickupStatus.Arrived,
                PickupStatus.Completed,
                PickupStatus.Cancelled,
                PickupStatus.Expired
            },
            [PickupStatus.Arrived] = new HashSet<PickupStatus>
            {
                PickupStatus.Completed,
                PickupStatus.Cancelled,
                PickupStatus.Expired
            },
            [PickupStatus.Completed] = new HashSet<PickupStatus>(),
            [PickupStatus.Cancelled] = new HashSet<PickupStatus>(),
            [PickupStatus.Expired] = new HashSet<PickupStatus>()
        };

    public static bool CanTransition(PickupStatus from, PickupStatus to)
        => AllowedTransitions.TryGetValue(from, out var allowed) && allowed.Contains(to);

    public static Result EnsureCanTransition(PickupStatus from, PickupStatus to)
    {
        if (CanTransition(from, to))
        {
            return Result.Success();
        }

        return Result.Failure(new Error(
            "pickup.invalid_transition",
            $"Pickup cannot transition from '{from}' to '{to}'."));
    }
}
