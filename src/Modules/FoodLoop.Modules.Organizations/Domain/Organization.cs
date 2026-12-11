namespace FoodLoop.Modules.Organizations.Domain;

/// <summary>
/// Represents a donor or recipient organization participating in FoodLoop.
/// </summary>
public sealed class Organization
{
    public const int MinNameLength = 2;
    public const int MaxNameLength = 200;
    public const int MaxRegistrationNumberLength = 100;

    private Organization()
    {
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string NormalizedName { get; private set; } = string.Empty;

    public string? RegistrationNumber { get; private set; }

    public OrganizationType Type { get; private set; }

    public OrganizationVerificationStatus VerificationStatus { get; private set; }

    public string? VerificationNotes { get; private set; }

    public string? SuspensionReason { get; private set; }

    public Guid CreatedByAccountId { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public DateTimeOffset? SubmittedAtUtc { get; private set; }

    public DateTimeOffset? VerifiedAtUtc { get; private set; }

    public DateTimeOffset? SuspendedAtUtc { get; private set; }

    public bool IsEligibleForMarketplace =>
        VerificationStatus == OrganizationVerificationStatus.Verified;

    /// <summary>
    /// Creates a new organization in the initial Draft verification state after validating invariants.
    /// </summary>
    public static Organization Create(
        string name,
        OrganizationType type,
        Guid createdByAccountId,
        string? registrationNumber,
        DateTimeOffset utcNow)
    {
        var trimmedName = ValidateName(name);
        ValidateType(type);

        if (createdByAccountId == Guid.Empty)
        {
            throw new ArgumentException("CreatedByAccountId cannot be empty.", nameof(createdByAccountId));
        }

        var normalizedRegNumber = ValidateRegistrationNumber(registrationNumber);

        return new Organization
        {
            Id = Guid.NewGuid(),
            Name = trimmedName,
            NormalizedName = NormalizeName(trimmedName),
            RegistrationNumber = normalizedRegNumber,
            Type = type,
            VerificationStatus = OrganizationVerificationStatus.Draft,
            CreatedByAccountId = createdByAccountId,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
    }

    public static string NormalizeName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return name.Trim().ToUpperInvariant();
    }

    public bool CanTransitionTo(OrganizationVerificationStatus targetStatus) =>
        (VerificationStatus, targetStatus) switch
        {
            (OrganizationVerificationStatus.Draft, OrganizationVerificationStatus.PendingReview) => true,
            (OrganizationVerificationStatus.NeedsMoreInfo, OrganizationVerificationStatus.PendingReview) => true,
            (OrganizationVerificationStatus.Rejected, OrganizationVerificationStatus.PendingReview) => true,
            (OrganizationVerificationStatus.PendingReview, OrganizationVerificationStatus.Verified) => true,
            (OrganizationVerificationStatus.PendingReview, OrganizationVerificationStatus.NeedsMoreInfo) => true,
            (OrganizationVerificationStatus.PendingReview, OrganizationVerificationStatus.Rejected) => true,
            (OrganizationVerificationStatus.Verified, OrganizationVerificationStatus.Suspended) => true,
            (OrganizationVerificationStatus.Suspended, OrganizationVerificationStatus.Verified) => true,
            _ => false
        };

    private static string ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Organization name is required.", nameof(name));
        }

        var trimmed = name.Trim();
        if (trimmed.Length < MinNameLength || trimmed.Length > MaxNameLength)
        {
            throw new ArgumentException(
                $"Organization name must be between {MinNameLength} and {MaxNameLength} characters.",
                nameof(name));
        }

        return trimmed;
    }

    private static void ValidateType(OrganizationType type)
    {
        if (!Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported organization type.");
        }
    }

    private static string? ValidateRegistrationNumber(string? registrationNumber)
    {
        if (string.IsNullOrWhiteSpace(registrationNumber))
        {
            return null;
        }

        var trimmed = registrationNumber.Trim();
        if (trimmed.Length > MaxRegistrationNumberLength)
        {
            throw new ArgumentException(
                $"Registration number cannot exceed {MaxRegistrationNumberLength} characters.",
                nameof(registrationNumber));
        }

        return trimmed;
    }
}
