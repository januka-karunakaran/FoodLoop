using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.SharedKernel;

namespace FoodLoop.Modules.Claims.Application;

/// <summary>
/// Validates idempotency keys and computes canonical SHA-256 payload fingerprints for claim creation.
/// </summary>
public static class ClaimIdempotencyFingerprint
{
    public static Result<string?> NormalizeKey(string? rawKey)
    {
        if (rawKey is null)
        {
            return Result.Success<string?>(null);
        }

        var trimmed = rawKey.Trim();
        if (trimmed.Length == 0 || trimmed.Length > Claim.MaxIdempotencyKeyLength)
        {
            return Result.Failure<string?>(new Error(
                "claims.invalid_idempotency_key",
                $"Idempotency-Key must be between 1 and {Claim.MaxIdempotencyKeyLength} characters."));
        }

        return Result.Success<string?>(trimmed);
    }

    public static string Compute(CreateClaimRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var canonical = string.Join(
            "|",
            request.OfferId.ToString("N"),
            request.RecipientOrganizationId.ToString("N"),
            request.Quantity.ToString("F3", CultureInfo.InvariantCulture),
            (request.UnitCode ?? string.Empty).Trim().ToUpperInvariant(),
            request.RequestedPickupDeadlineUtc?.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture) ?? "null");

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
