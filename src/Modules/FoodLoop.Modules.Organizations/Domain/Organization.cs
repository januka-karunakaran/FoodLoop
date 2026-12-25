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

    public bool IsFlagged { get; private set; }

    public string? FlagReason { get; private set; }

    public DateTimeOffset? FlaggedAtUtc { get; private set; }

    public string? AddressLine1 { get; private set; }

    public string? City { get; private set; }

    public string? District { get; private set; }

    public string? PostalCode { get; private set; }

    public string? ContactPhone { get; private set; }

    public string? ContactEmail { get; private set; }

    public string? ServiceAreaDescription { get; private set; }

    public double? Latitude { get; private set; }

    public double? Longitude { get; private set; }

    public Guid CreatedByAccountId { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public DateTimeOffset? SubmittedAtUtc { get; private set; }

    public DateTimeOffset? VerifiedAtUtc { get; private set; }

    public DateTimeOffset? SuspendedAtUtc { get; private set; }

    public bool IsEligibleForMarketplace =>
        VerificationStatus == OrganizationVerificationStatus.Verified;

    public bool HasCompleteProfileMetadata =>
        !string.IsNullOrWhiteSpace(AddressLine1) &&
        !string.IsNullOrWhiteSpace(City) &&
        !string.IsNullOrWhiteSpace(District) &&
        !string.IsNullOrWhiteSpace(ContactPhone) &&
        !string.IsNullOrWhiteSpace(ContactEmail) &&
        !string.IsNullOrWhiteSpace(ServiceAreaDescription);

    /// <summary>
    /// Updates address, contact, and service area metadata after validating field lengths and coordinate bounds.
    /// </summary>
    public void UpdateProfile(
        string addressLine1,
        string city,
        string district,
        string? postalCode,
        string contactPhone,
        string contactEmail,
        string serviceAreaDescription,
        double? latitude,
        double? longitude,
        DateTimeOffset utcNow)
    {
        AddressLine1 = ValidateRequiredField(addressLine1, 200, nameof(addressLine1));
        City = ValidateRequiredField(city, 100, nameof(city));
        District = ValidateRequiredField(district, 100, nameof(district));
        PostalCode = string.IsNullOrWhiteSpace(postalCode) ? null : ValidateRequiredField(postalCode, 20, nameof(postalCode));
        ContactPhone = ValidateRequiredField(contactPhone, 40, nameof(contactPhone));
        ContactEmail = ValidateRequiredField(contactEmail, 320, nameof(contactEmail));
        ServiceAreaDescription = ValidateRequiredField(serviceAreaDescription, 500, nameof(serviceAreaDescription));

        if (latitude.HasValue != longitude.HasValue)
        {
            throw new ArgumentException("Latitude and longitude must either both be provided or both be omitted.");
        }

        if (latitude.HasValue && (latitude.Value < -90d || latitude.Value > 90d || double.IsNaN(latitude.Value)))
        {
            throw new ArgumentOutOfRangeException(nameof(latitude), "Latitude must be between -90 and 90.");
        }

        if (longitude.HasValue && (longitude.Value < -180d || longitude.Value > 180d || double.IsNaN(longitude.Value)))
        {
            throw new ArgumentOutOfRangeException(nameof(longitude), "Longitude must be between -180 and 180.");
        }

        Latitude = latitude;
        Longitude = longitude;
        UpdatedAtUtc = utcNow;
    }

    public void SubmitForVerification(bool hasEvidence, DateTimeOffset utcNow)
    {
        if (!CanTransitionTo(OrganizationVerificationStatus.PendingReview))
        {
            throw new InvalidOperationException(
                $"Cannot submit organization for verification from '{VerificationStatus}' status.");
        }

        if (!HasCompleteProfileMetadata)
        {
            throw new InvalidOperationException(
                "Organization address, contact, and service area metadata must be completed before verification submission.");
        }

        if (!hasEvidence)
        {
            throw new InvalidOperationException(
                "At least one verification evidence document must be uploaded before verification submission.");
        }

        VerificationStatus = OrganizationVerificationStatus.PendingReview;
        VerificationNotes = null;
        SubmittedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
    }

    public void Approve(string? notes, DateTimeOffset utcNow)
    {
        if (VerificationStatus != OrganizationVerificationStatus.PendingReview)
        {
            throw new InvalidOperationException(
                $"Cannot approve organization from '{VerificationStatus}' status.");
        }

        VerificationStatus = OrganizationVerificationStatus.Verified;
        VerificationNotes = string.IsNullOrWhiteSpace(notes) ? null : ValidateRequiredField(notes, 2000, nameof(notes));
        VerifiedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
    }

    public void RequestMoreInfo(string notes, DateTimeOffset utcNow)
    {
        if (!CanTransitionTo(OrganizationVerificationStatus.NeedsMoreInfo))
        {
            throw new InvalidOperationException(
                $"Cannot request more info from '{VerificationStatus}' status.");
        }

        VerificationNotes = ValidateRequiredField(notes, 2000, nameof(notes));
        VerificationStatus = OrganizationVerificationStatus.NeedsMoreInfo;
        UpdatedAtUtc = utcNow;
    }

    public void Reject(string notes, DateTimeOffset utcNow)
    {
        if (!CanTransitionTo(OrganizationVerificationStatus.Rejected))
        {
            throw new InvalidOperationException(
                $"Cannot reject organization from '{VerificationStatus}' status.");
        }

        VerificationNotes = ValidateRequiredField(notes, 2000, nameof(notes));
        VerificationStatus = OrganizationVerificationStatus.Rejected;
        UpdatedAtUtc = utcNow;
    }

    public void Suspend(string reason, DateTimeOffset utcNow)
    {
        if (!CanTransitionTo(OrganizationVerificationStatus.Suspended))
        {
            throw new InvalidOperationException(
                $"Cannot suspend organization from '{VerificationStatus}' status.");
        }

        SuspensionReason = ValidateRequiredField(reason, 1000, nameof(reason));
        VerificationStatus = OrganizationVerificationStatus.Suspended;
        SuspendedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
    }

    public void Reinstate(string? notes, DateTimeOffset utcNow)
    {
        if (VerificationStatus != OrganizationVerificationStatus.Suspended)
        {
            throw new InvalidOperationException(
                $"Cannot reinstate organization from '{VerificationStatus}' status.");
        }

        SuspensionReason = null;
        SuspendedAtUtc = null;
        VerificationNotes = string.IsNullOrWhiteSpace(notes) ? null : ValidateRequiredField(notes, 2000, nameof(notes));
        VerificationStatus = OrganizationVerificationStatus.Verified;
        UpdatedAtUtc = utcNow;
    }

    public void Flag(string reason, DateTimeOffset utcNow)
    {
        FlagReason = ValidateRequiredField(reason, 1000, nameof(reason));
        IsFlagged = true;
        FlaggedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
    }

    public void ClearFlag(DateTimeOffset utcNow)
    {
        if (!IsFlagged)
        {
            throw new InvalidOperationException("Organization is not currently flagged.");
        }

        IsFlagged = false;
        FlagReason = null;
        FlaggedAtUtc = null;
        UpdatedAtUtc = utcNow;
    }

    private static string ValidateRequiredField(string value, int maxLength, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"{paramName} is required.", paramName);
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"{paramName} cannot exceed {maxLength} characters.", paramName);
        }

        return trimmed;
    }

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
