using System.ComponentModel.DataAnnotations;

namespace FoodLoop.Api.Options;

/// <summary>
/// Configuration options governing food safety display and claim hold defaults.
/// </summary>
public sealed class FoodSafetyOptions
{
    public const string SectionName = "FoodSafety";

    [Required(AllowEmptyStrings = false)]
    public string DisplayTimeZone { get; init; } = "Asia/Colombo";

    [Range(5, 1440)]
    public int MaxClaimHoldMinutes { get; init; } = 120;
}
