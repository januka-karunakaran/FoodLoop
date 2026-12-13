namespace FoodLoop.Modules.Offers.Domain;

/// <summary>
/// Canonical lifecycle statuses for surplus food offers defined in the FoodLoop SRS.
/// </summary>
public enum FoodOfferStatus
{
    Draft = 0,
    Published = 1,
    PartiallyReserved = 2,
    FullyReserved = 3,
    Completed = 4,
    Expired = 5,
    Cancelled = 6,
    RemovedByModeration = 7
}
