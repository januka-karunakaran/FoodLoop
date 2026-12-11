using System.ComponentModel.DataAnnotations;

namespace FoodLoop.Api.Options;

/// <summary>
/// Fixed-window rate limiting options for authentication endpoints.
/// </summary>
public sealed class AuthRateLimitOptions
{
    public const string SectionName = "AuthRateLimit";

    [Range(1, 10000)]
    public int PermitLimit { get; init; } = 30;

    [Range(1, 3600)]
    public int WindowSeconds { get; init; } = 60;
}
