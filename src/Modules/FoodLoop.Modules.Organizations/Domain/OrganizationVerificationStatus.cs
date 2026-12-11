namespace FoodLoop.Modules.Organizations.Domain;

/// <summary>
/// Verification and eligibility lifecycle state for an organization.
/// </summary>
public enum OrganizationVerificationStatus
{
    Draft = 0,
    PendingReview = 1,
    NeedsMoreInfo = 2,
    Verified = 3,
    Rejected = 4,
    Suspended = 5
}
