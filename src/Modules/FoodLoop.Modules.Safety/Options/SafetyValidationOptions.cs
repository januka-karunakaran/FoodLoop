using System.ComponentModel.DataAnnotations;

namespace FoodLoop.Modules.Safety.Options;

/// <summary>
/// Configurable food safety declaration and time-window validation rules.
/// </summary>
public sealed class SafetyValidationOptions
{
    public const string SectionName = "SafetyValidation";

    public bool RequireDonorSafetyAttestation { get; set; } = true;

    public bool RequireAllergenInfo { get; set; } = true;

    public bool RequirePreparedTimestampForPreparedMeals { get; set; } = true;

    public bool RequireHandlingNotesForColdChain { get; set; }

    public bool EnforceColdChainStorageForPerishables { get; set; } = true;

    [Range(1, 168)]
    public int MaxPreparedAgeHoursForPreparedMeals { get; set; } = 24;

    [Range(0, 1440)]
    public int MinRemainingShelfLifeMinutesAtPublish { get; set; } = 30;
}
