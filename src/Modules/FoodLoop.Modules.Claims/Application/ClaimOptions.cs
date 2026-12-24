namespace FoodLoop.Modules.Claims.Application;

public sealed class ClaimOptions
{
    public const string SectionName = "Claims";

    public int DefaultHoldMinutes { get; set; } = 60;

    public int MinLeadTimeBeforePickupEndMinutes { get; set; } = 5;
}
