namespace FoodLoop.Modules.Offers.Domain;

/// <summary>
/// Donor-declared storage condition for a surplus food offer.
/// </summary>
public enum StorageCondition
{
    Ambient = 1,
    Chilled = 2,
    Frozen = 3,
    HotHeld = 4
}
