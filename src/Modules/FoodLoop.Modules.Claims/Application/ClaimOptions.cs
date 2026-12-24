namespace FoodLoop.Modules.Claims.Application;

public sealed class ClaimOptions
{
    public const string SectionName = "Claims";

    public int DefaultHoldMinutes { get; set; } = 60;

    public int MinLeadTimeBeforePickupEndMinutes { get; set; } = 5;

    public bool AutoAcceptEnabled { get; set; }

    public decimal? AutoAcceptMaxQuantity { get; set; }

    public bool AllowPartialApproval { get; set; } = true;

    public bool ShouldAutoAccept(decimal quantity)
        => AutoAcceptEnabled && (!AutoAcceptMaxQuantity.HasValue || quantity <= AutoAcceptMaxQuantity.Value);
}
