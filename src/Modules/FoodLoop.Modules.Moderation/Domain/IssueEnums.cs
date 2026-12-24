namespace FoodLoop.Modules.Moderation.Domain;

/// <summary>
/// Controlled issue report categories for FoodLoop moderation and handover disputes.
/// </summary>
public enum IssueType
{
    NoShow = 1,
    QuantityMismatch = 2,
    PackagingDamage = 3,
    UnsafeFood = 4,
    InaccurateListing = 5,
    SuspiciousActivity = 6,
    HarassmentOrAbuse = 7,
    Other = 8
}

/// <summary>
/// Entity target linked to an issue report.
/// </summary>
public enum IssueTargetKind
{
    Offer = 1,
    Claim = 2,
    Pickup = 3,
    Organization = 4
}

/// <summary>
/// Moderation lifecycle status for an issue report.
/// </summary>
public enum IssueStatus
{
    Open = 1,
    UnderReview = 2,
    ActionTaken = 3,
    Resolved = 4,
    Dismissed = 5
}
