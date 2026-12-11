using System.Security.Cryptography;
using System.Text;

namespace FoodLoop.Modules.Organizations.Domain;

/// <summary>
/// Represents a single-use, expiring staff or collector invitation token for an organization.
/// </summary>
public sealed class OrganizationInvitation
{
    private OrganizationInvitation()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public string InvitedEmail { get; private set; } = string.Empty;

    public string NormalizedInvitedEmail { get; private set; } = string.Empty;

    public OrganizationRole Role { get; private set; }

    public string TokenHash { get; private set; } = string.Empty;

    public Guid InvitedByAccountId { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset ExpiresAtUtc { get; private set; }

    public DateTimeOffset? AcceptedAtUtc { get; private set; }

    public Guid? AcceptedByAccountId { get; private set; }

    public DateTimeOffset? RevokedAtUtc { get; private set; }

    public static OrganizationInvitation Create(
        Guid organizationId,
        string invitedEmail,
        OrganizationRole role,
        string rawToken,
        Guid invitedByAccountId,
        DateTimeOffset utcNow,
        TimeSpan lifetime)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (invitedByAccountId == Guid.Empty)
        {
            throw new ArgumentException("InvitedByAccountId cannot be empty.", nameof(invitedByAccountId));
        }

        if (role != OrganizationRole.Staff && role != OrganizationRole.Collector)
        {
            throw new ArgumentOutOfRangeException(nameof(role), role, "Invitations may only grant Staff or Collector roles.");
        }

        if (string.IsNullOrWhiteSpace(invitedEmail))
        {
            throw new ArgumentException("Invited email is required.", nameof(invitedEmail));
        }

        if (string.IsNullOrWhiteSpace(rawToken))
        {
            throw new ArgumentException("Raw invitation token is required.", nameof(rawToken));
        }

        if (lifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "Invitation lifetime must be positive.");
        }

        var trimmedEmail = invitedEmail.Trim();
        return new OrganizationInvitation
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            InvitedEmail = trimmedEmail,
            NormalizedInvitedEmail = NormalizeEmail(trimmedEmail),
            Role = role,
            TokenHash = HashToken(rawToken),
            InvitedByAccountId = invitedByAccountId,
            CreatedAtUtc = utcNow,
            ExpiresAtUtc = utcNow.Add(lifetime)
        };
    }

    public static string NormalizeEmail(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        return email.Trim().ToUpperInvariant();
    }

    public static string HashToken(string rawToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawToken);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken.Trim()));
        return Convert.ToHexStringLower(bytes);
    }

    public void Accept(Guid accountId, string actorEmail, DateTimeOffset utcNow)
    {
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("AccountId cannot be empty.", nameof(accountId));
        }

        if (AcceptedAtUtc.HasValue)
        {
            throw new InvalidOperationException("Invitation has already been accepted.");
        }

        if (RevokedAtUtc.HasValue)
        {
            throw new InvalidOperationException("Invitation has been revoked.");
        }

        if (ExpiresAtUtc <= utcNow)
        {
            throw new InvalidOperationException("Invitation has expired.");
        }

        if (!string.Equals(NormalizedInvitedEmail, NormalizeEmail(actorEmail), StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Invitation was issued for a different email address.");
        }

        AcceptedAtUtc = utcNow;
        AcceptedByAccountId = accountId;
    }
}
