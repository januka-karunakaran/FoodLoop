using System.Security.Cryptography;
using System.Text;

namespace FoodLoop.Modules.Pickup.Application;

/// <summary>
/// Generates cryptographically random one-time pickup codes and computes/verifies salted SHA-256 hashes.
/// </summary>
public static class PickupCodeGenerator
{
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    public const int CodeLength = 8;

    public static string GenerateCode()
        => RandomNumberGenerator.GetString(Alphabet, CodeLength);

    public static string HashCode(Guid pickupId, string code)
    {
        var normalized = code.Trim().ToUpperInvariant();
        var bytes = Encoding.UTF8.GetBytes($"{pickupId:N}:{normalized}");
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexStringLower(hash);
    }

    public static bool FixedTimeEquals(string expectedHexHash, string presentedHexHash)
    {
        var a = Encoding.UTF8.GetBytes(expectedHexHash);
        var b = Encoding.UTF8.GetBytes(presentedHexHash);
        return CryptographicOperations.FixedTimeEquals(a, b);
    }
}
