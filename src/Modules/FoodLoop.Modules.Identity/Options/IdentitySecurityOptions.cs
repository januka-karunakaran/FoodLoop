using System.ComponentModel.DataAnnotations;

namespace FoodLoop.Modules.Identity.Options;

/// <summary>
/// Security settings governing password complexity, lockout thresholds, and verification requirements.
/// </summary>
public sealed class IdentitySecurityOptions
{
    public const string SectionName = "IdentitySecurity";

    [Range(8, 128)]
    public int MinPasswordLength { get; init; } = 12;

    public bool RequireUppercase { get; init; } = true;

    public bool RequireLowercase { get; init; } = true;

    public bool RequireDigit { get; init; } = true;

    public bool RequireNonAlphanumeric { get; init; } = true;

    [Range(3, 20)]
    public int MaxFailedAccessAttempts { get; init; } = 5;

    [Range(1, 1440)]
    public int LockoutMinutes { get; init; } = 15;

    public bool RequireEmailVerificationForLogin { get; init; } = true;
}
