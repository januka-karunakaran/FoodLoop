using FoodLoop.Modules.Identity.Domain;

namespace FoodLoop.Modules.Identity.Security;

/// <summary>
/// Centralized authorization policy names for FoodLoop platform roles.
/// </summary>
public static class AuthorizationPolicies
{
    public const string RequireDonor = "Policy.Donor";
    public const string RequireRecipientOrganization = "Policy.RecipientOrganization";
    public const string RequireCollector = "Policy.Collector";
    public const string RequireAdministrator = "Policy.Administrator";

    public static string ForRole(PlatformRole role) => role switch
    {
        PlatformRole.Donor => RequireDonor,
        PlatformRole.RecipientOrganization => RequireRecipientOrganization,
        PlatformRole.Collector => RequireCollector,
        PlatformRole.Administrator => RequireAdministrator,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Unsupported platform role.")
    };
}
