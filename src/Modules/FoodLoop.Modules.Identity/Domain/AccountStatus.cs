namespace FoodLoop.Modules.Identity.Domain;

/// <summary>
/// Lifecycle status of a FoodLoop user account.
/// </summary>
public enum AccountStatus
{
    PendingVerification = 1,
    Active = 2,
    Suspended = 3
}
