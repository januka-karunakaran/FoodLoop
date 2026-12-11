using System.Security.Cryptography;
using System.Text;

namespace FoodLoop.Modules.Identity.Domain;

/// <summary>
/// Persistent refresh token session supporting family-based rotation and reuse detection.
/// </summary>
public sealed class RefreshTokenSession
{
    private RefreshTokenSession()
    {
    }

    public Guid Id { get; private set; }

    public Guid FamilyId { get; private set; }

    public Guid UserAccountId { get; private set; }

    public string TokenHash { get; private set; } = string.Empty;

    public DateTimeOffset ExpiresAtUtc { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset? UsedAtUtc { get; private set; }

    public DateTimeOffset? RevokedAtUtc { get; private set; }

    public string? RevocationReason { get; private set; }

    public Guid? ReplacedByTokenId { get; private set; }

    public static string GenerateRawToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(48);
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

    public static (RefreshTokenSession Entity, string RawToken) CreateNewFamily(
        Guid userAccountId,
        TimeSpan lifetime,
        DateTimeOffset nowUtc)
    {
        return CreateInFamily(Guid.NewGuid(), userAccountId, lifetime, nowUtc);
    }

    public static (RefreshTokenSession Entity, string RawToken) CreateInFamily(
        Guid familyId,
        Guid userAccountId,
        TimeSpan lifetime,
        DateTimeOffset nowUtc)
    {
        var rawToken = GenerateRawToken();
        var entity = new RefreshTokenSession
        {
            Id = Guid.NewGuid(),
            FamilyId = familyId,
            UserAccountId = userAccountId,
            TokenHash = HashToken(rawToken),
            ExpiresAtUtc = nowUtc.Add(lifetime),
            CreatedAtUtc = nowUtc
        };

        return (entity, rawToken);
    }

    public bool IsActive(DateTimeOffset nowUtc) =>
        UsedAtUtc is null && RevokedAtUtc is null && ExpiresAtUtc > nowUtc;

    public void MarkUsed(Guid replacedByTokenId, DateTimeOffset nowUtc)
    {
        UsedAtUtc = nowUtc;
        ReplacedByTokenId = replacedByTokenId;
    }

    public void Revoke(string reason, DateTimeOffset nowUtc)
    {
        if (RevokedAtUtc is null)
        {
            RevokedAtUtc = nowUtc;
            RevocationReason = reason;
        }
    }
}
