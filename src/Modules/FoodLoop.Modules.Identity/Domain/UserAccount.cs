namespace FoodLoop.Modules.Identity.Domain;

/// <summary>
/// Persistent user account entity with normalized unique email constraint.
/// </summary>
public sealed class UserAccount
{
    private UserAccount()
    {
    }

    public Guid Id { get; private set; }

    public string Email { get; private set; } = string.Empty;

    public string NormalizedEmail { get; private set; } = string.Empty;

    public string FullName { get; private set; } = string.Empty;

    public string PasswordHash { get; private set; } = string.Empty;

    public PlatformRole Role { get; private set; }

    public AccountStatus Status { get; private set; }

    public int AccessFailedCount { get; private set; }

    public DateTimeOffset? LockoutEndUtc { get; private set; }

    public DateTimeOffset? EmailVerifiedAtUtc { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static string NormalizeEmail(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        return email.Trim().ToUpperInvariant();
    }

    public static UserAccount Create(
        string email,
        string fullName,
        string passwordHash,
        PlatformRole role,
        DateTimeOffset nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        var trimmedEmail = email.Trim();

        return new UserAccount
        {
            Id = Guid.NewGuid(),
            Email = trimmedEmail,
            NormalizedEmail = NormalizeEmail(trimmedEmail),
            FullName = fullName.Trim(),
            PasswordHash = passwordHash,
            Role = role,
            Status = AccountStatus.PendingVerification,
            AccessFailedCount = 0,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };
    }

    public void MarkEmailVerified(DateTimeOffset nowUtc)
    {
        EmailVerifiedAtUtc ??= nowUtc;
        if (Status == AccountStatus.PendingVerification)
        {
            Status = AccountStatus.Active;
        }

        UpdatedAtUtc = nowUtc;
    }

    public void Suspend(DateTimeOffset nowUtc)
    {
        Status = AccountStatus.Suspended;
        UpdatedAtUtc = nowUtc;
    }

    public void RecordFailedAccess(int maxFailedAttempts, TimeSpan lockoutDuration, DateTimeOffset nowUtc)
    {
        AccessFailedCount++;
        if (AccessFailedCount >= maxFailedAttempts)
        {
            LockoutEndUtc = nowUtc.Add(lockoutDuration);
        }

        UpdatedAtUtc = nowUtc;
    }

    public void ResetAccessFailedCount(DateTimeOffset nowUtc)
    {
        AccessFailedCount = 0;
        LockoutEndUtc = null;
        UpdatedAtUtc = nowUtc;
    }

    public void UpdatePasswordHash(string newPasswordHash, DateTimeOffset nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newPasswordHash);
        PasswordHash = newPasswordHash;
        UpdatedAtUtc = nowUtc;
    }
}
