namespace FoodLoop.SharedKernel;

/// <summary>
/// Represents a structured domain or application error.
/// </summary>
/// <param name="Code">Stable machine-readable error code.</param>
/// <param name="Message">Human-readable error description.</param>
public sealed record Error(string Code, string Message)
{
    public static readonly Error None = new(string.Empty, string.Empty);

    public static readonly Error NullValue = new("General.NullValue", "A required value was null.");
}
