using System.Security.Cryptography;
using System.Text;
using FoodLoop.SharedKernel;

namespace FoodLoop.Modules.Identity.Domain;

/// <summary>
/// Single-use, expiring email verification token stored exclusively as a SHA-256 hash.
/// </summary>
public sealed class EmailVerificationToken
{
    private EmailVerificationToken()
    {
    }

    public Guid Id { get; private set; }

    public Guid UserAccountId { get; private set; }

    public string TokenHash { get; private set; } = string.Empty;

    public DateTimeOffset ExpiresAtUtc { get; private set; }

    public DateTimeOffset? ConsumedAtUtc { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public static string GenerateRawToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    public static string HashToken(string rawToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawToken);
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken.Trim()));
        return Convert.ToHexString(hashBytes);
    }

    public static (EmailVerificationToken Entity, string RawToken) Create(
        Guid userAccountId,
        TimeSpan lifetime,
        DateTimeOffset nowUtc)
    {
        var rawToken = GenerateRawToken();
        var entity = new EmailVerificationToken
        {
            Id = Guid.NewGuid(),
            UserAccountId = userAccountId,
            TokenHash = HashToken(rawToken),
            ExpiresAtUtc = nowUtc.Add(lifetime),
            CreatedAtUtc = nowUtc
        };

        return (entity, rawToken);
    }

    public Result TryConsume(DateTimeOffset nowUtc)
    {
        if (ConsumedAtUtc is not null)
        {
            return Result.Failure(new Error(
                "Identity.VerificationTokenAlreadyUsed",
                "Verification token has already been used."));
        }

        if (ExpiresAtUtc <= nowUtc)
        {
            return Result.Failure(new Error(
                "Identity.VerificationTokenExpired",
                "Verification token has expired."));
        }

        ConsumedAtUtc = nowUtc;
        return Result.Success();
    }
}
