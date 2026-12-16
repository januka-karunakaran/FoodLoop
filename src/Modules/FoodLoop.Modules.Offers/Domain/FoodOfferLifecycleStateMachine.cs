namespace FoodLoop.Modules.Offers.Domain;

/// <summary>
/// Authoritative lifecycle state machine governing transitions across all eight SRS food offer statuses.
/// </summary>
public static class FoodOfferLifecycleStateMachine
{
    private static readonly Dictionary<FoodOfferStatus, FoodOfferStatus[]> AllowedTransitions = new()
    {
        [FoodOfferStatus.Draft] =
        [
            FoodOfferStatus.Published,
            FoodOfferStatus.Cancelled,
            FoodOfferStatus.RemovedByModeration
        ],
        [FoodOfferStatus.Published] =
        [
            FoodOfferStatus.PartiallyReserved,
            FoodOfferStatus.FullyReserved,
            FoodOfferStatus.Expired,
            FoodOfferStatus.Cancelled,
            FoodOfferStatus.RemovedByModeration
        ],
        [FoodOfferStatus.PartiallyReserved] =
        [
            FoodOfferStatus.Published,
            FoodOfferStatus.FullyReserved,
            FoodOfferStatus.Completed,
            FoodOfferStatus.Expired,
            FoodOfferStatus.Cancelled,
            FoodOfferStatus.RemovedByModeration
        ],
        [FoodOfferStatus.FullyReserved] =
        [
            FoodOfferStatus.Published,
            FoodOfferStatus.PartiallyReserved,
            FoodOfferStatus.Completed,
            FoodOfferStatus.Expired,
            FoodOfferStatus.Cancelled,
            FoodOfferStatus.RemovedByModeration
        ],
        [FoodOfferStatus.Completed] = [],
        [FoodOfferStatus.Expired] = [],
        [FoodOfferStatus.Cancelled] = [],
        [FoodOfferStatus.RemovedByModeration] = []
    };

    public static bool CanTransition(FoodOfferStatus from, FoodOfferStatus to) =>
        Enum.IsDefined(from) &&
        Enum.IsDefined(to) &&
        AllowedTransitions.TryGetValue(from, out var allowed) &&
        allowed.Contains(to);

    public static void EnsureCanTransition(FoodOfferStatus from, FoodOfferStatus to)
    {
        if (!Enum.IsDefined(from))
        {
            throw new ArgumentOutOfRangeException(nameof(from), from, "Unsupported source offer status.");
        }

        if (!Enum.IsDefined(to))
        {
            throw new ArgumentOutOfRangeException(nameof(to), to, "Unsupported target offer status.");
        }

        if (!CanTransition(from, to))
        {
            throw new InvalidOperationException(
                $"Illegal offer lifecycle transition from '{from}' to '{to}'.");
        }
    }

    public static bool IsTerminal(FoodOfferStatus status) =>
        status is FoodOfferStatus.Completed
            or FoodOfferStatus.Expired
            or FoodOfferStatus.Cancelled
            or FoodOfferStatus.RemovedByModeration;

    public static IReadOnlyCollection<FoodOfferStatus> GetAllowedTransitions(FoodOfferStatus from)
    {
        if (!Enum.IsDefined(from))
        {
            throw new ArgumentOutOfRangeException(nameof(from), from, "Unsupported offer status.");
        }

        return AllowedTransitions[from];
    }
}
