using NetTopologySuite.Geometries;

namespace FoodLoop.Modules.Offers.Domain;

/// <summary>
/// Represents a surplus food offer aggregate with exact decimal(18,3) quantity invariants.
/// </summary>
public sealed class FoodOffer
{
    public const int MinTitleLength = 3;
    public const int MaxTitleLength = 200;
    public const int MaxDescriptionLength = 2000;
    public const int QuantityScale = 3;

    private FoodOffer()
    {
    }

    public Guid Id { get; private set; }

    public Guid DonorOrganizationId { get; private set; }

    public Guid CreatedByAccountId { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string Description { get; private set; } = string.Empty;

    public FoodCategory Category { get; private set; }

    public MeasurementUnit Unit { get; private set; }

    public FoodOfferStatus Status { get; private set; }

    public decimal TotalQuantity { get; private set; }

    public decimal ReservedQuantity { get; private set; }

    public decimal CollectedQuantity { get; private set; }

    public decimal AvailableQuantity => TotalQuantity - ReservedQuantity - CollectedQuantity;

    public DateTimeOffset? PickupWindowStartUtc { get; private set; }

    public DateTimeOffset? PickupWindowEndUtc { get; private set; }

    public DateTimeOffset? ExpiresAtUtc { get; private set; }

    public string? PickupAddress { get; private set; }

    public string? PickupCity { get; private set; }

    public string? PickupDistrict { get; private set; }

    public double? PickupLatitude { get; private set; }

    public double? PickupLongitude { get; private set; }

    public Point? PickupLocation { get; private set; }

    public bool HasValidPickupLocationAndWindow =>
        PickupWindowStartUtc.HasValue &&
        PickupWindowEndUtc.HasValue &&
        ExpiresAtUtc.HasValue &&
        !string.IsNullOrWhiteSpace(PickupAddress) &&
        !string.IsNullOrWhiteSpace(PickupCity) &&
        !string.IsNullOrWhiteSpace(PickupDistrict) &&
        PickupLatitude.HasValue &&
        PickupLongitude.HasValue;

    public StorageCondition? StorageCondition { get; private set; }

    public string? AllergenInfo { get; private set; }

    public string? HandlingNotes { get; private set; }

    public DateTimeOffset? PreparedAtUtc { get; private set; }

    public DateTimeOffset? BestBeforeUtc { get; private set; }

    public bool DonorSafetyAttestationConfirmed { get; private set; }

    public bool HasSafetyDetails =>
        StorageCondition.HasValue &&
        BestBeforeUtc.HasValue &&
        DonorSafetyAttestationConfirmed &&
        !string.IsNullOrWhiteSpace(AllergenInfo);

    public int ConcurrencyVersion { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public DateTimeOffset? PublishedAtUtc { get; private set; }

    public string? CancellationReason { get; private set; }

    public DateTimeOffset? CancelledAtUtc { get; private set; }

    public static FoodOffer CreateDraft(
        Guid donorOrganizationId,
        Guid createdByAccountId,
        string title,
        string description,
        FoodCategory category,
        MeasurementUnit unit,
        decimal totalQuantity,
        DateTimeOffset utcNow)
    {
        if (donorOrganizationId == Guid.Empty)
        {
            throw new ArgumentException("DonorOrganizationId cannot be empty.", nameof(donorOrganizationId));
        }

        if (createdByAccountId == Guid.Empty)
        {
            throw new ArgumentException("CreatedByAccountId cannot be empty.", nameof(createdByAccountId));
        }

        var trimmedTitle = ValidateTitle(title);
        var trimmedDescription = ValidateDescription(description);
        FoodCategoryUnitCatalog.ValidateCompatibility(category, unit);
        ValidatePositiveQuantity(totalQuantity, nameof(totalQuantity));

        return new FoodOffer
        {
            Id = Guid.NewGuid(),
            DonorOrganizationId = donorOrganizationId,
            CreatedByAccountId = createdByAccountId,
            Title = trimmedTitle,
            Description = trimmedDescription,
            Category = category,
            Unit = unit,
            Status = FoodOfferStatus.Draft,
            TotalQuantity = totalQuantity,
            ReservedQuantity = 0m,
            CollectedQuantity = 0m,
            ConcurrencyVersion = 1,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
    }

    public void AllocateReservation(decimal quantity, DateTimeOffset utcNow)
    {
        ValidatePositiveQuantity(quantity, nameof(quantity));

        if (quantity > AvailableQuantity)
        {
            throw new InvalidOperationException(
                $"Cannot reserve {quantity}; only {AvailableQuantity} is available.");
        }

        ReservedQuantity += quantity;
        SyncActiveStatusFromQuantities();
        Touch(utcNow);
    }

    public void ReleaseReservation(decimal quantity, DateTimeOffset utcNow)
    {
        ValidatePositiveQuantity(quantity, nameof(quantity));

        if (quantity > ReservedQuantity)
        {
            throw new InvalidOperationException(
                $"Cannot release {quantity}; only {ReservedQuantity} is reserved.");
        }

        ReservedQuantity -= quantity;
        SyncActiveStatusFromQuantities();
        Touch(utcNow);
    }

    public void MarkCollected(decimal quantity, DateTimeOffset utcNow)
    {
        ValidatePositiveQuantity(quantity, nameof(quantity));

        if (quantity > ReservedQuantity)
        {
            throw new InvalidOperationException(
                $"Cannot mark {quantity} collected; only {ReservedQuantity} is reserved.");
        }

        ReservedQuantity -= quantity;
        CollectedQuantity += quantity;
        SyncActiveStatusFromQuantities();
        Touch(utcNow);
    }

    public void TransitionTo(FoodOfferStatus targetStatus, DateTimeOffset utcNow)
    {
        FoodOfferLifecycleStateMachine.EnsureCanTransition(Status, targetStatus);
        Status = targetStatus;
        Touch(utcNow);
    }

    public void Publish(DateTimeOffset utcNow) => TransitionTo(FoodOfferStatus.Published, utcNow);

    public void PublishForMarketplace(DateTimeOffset utcNow)
    {
        FoodOfferLifecycleStateMachine.EnsureCanTransition(Status, FoodOfferStatus.Published);

        if (!HasValidPickupLocationAndWindow)
        {
            throw new InvalidOperationException(
                "Pickup window and location must be completed before publishing an offer.");
        }

        if (PickupWindowEndUtc!.Value <= utcNow)
        {
            throw new InvalidOperationException(
                "Pickup window end must be in the future at the time of publication.");
        }

        if (!HasSafetyDetails)
        {
            throw new InvalidOperationException(
                "Donor-declared food safety details and attestation must be completed before publishing an offer.");
        }

        Status = FoodOfferStatus.Published;
        PublishedAtUtc = utcNow;
        Touch(utcNow);
    }

    public void MarkExpired(DateTimeOffset utcNow) => TransitionTo(FoodOfferStatus.Expired, utcNow);

    public void Cancel(DateTimeOffset utcNow) => TransitionTo(FoodOfferStatus.Cancelled, utcNow);

    public void CancelWithReason(string reason, DateTimeOffset utcNow)
    {
        FoodOfferLifecycleStateMachine.EnsureCanTransition(Status, FoodOfferStatus.Cancelled);
        CancellationReason = ValidateRequiredLocationField(reason, 500, nameof(reason));
        CancelledAtUtc = utcNow;
        Status = FoodOfferStatus.Cancelled;
        Touch(utcNow);
    }

    public void AdjustTotalQuantity(decimal newTotalQuantity, DateTimeOffset utcNow)
    {
        if (FoodOfferLifecycleStateMachine.IsTerminal(Status))
        {
            throw new InvalidOperationException(
                $"Cannot adjust quantity when offer is in terminal '{Status}' status.");
        }

        ValidatePositiveQuantity(newTotalQuantity, nameof(newTotalQuantity));

        var allocated = ReservedQuantity + CollectedQuantity;
        if (newTotalQuantity < allocated)
        {
            throw new InvalidOperationException(
                $"Total quantity ({newTotalQuantity}) cannot be reduced below allocated quantity ({allocated}).");
        }

        TotalQuantity = newTotalQuantity;
        SyncActiveStatusFromQuantities();
        Touch(utcNow);
    }

    public void RemoveByModeration(DateTimeOffset utcNow) => TransitionTo(FoodOfferStatus.RemovedByModeration, utcNow);

    public void Complete(DateTimeOffset utcNow) => TransitionTo(FoodOfferStatus.Completed, utcNow);

    public void SetPickupWindowAndLocation(
        DateTimeOffset pickupWindowStartUtc,
        DateTimeOffset pickupWindowEndUtc,
        DateTimeOffset expiresAtUtc,
        string pickupAddress,
        string pickupCity,
        string pickupDistrict,
        double pickupLatitude,
        double pickupLongitude,
        DateTimeOffset utcNow)
    {
        if (Status != FoodOfferStatus.Draft)
        {
            throw new InvalidOperationException(
                $"Pickup window and location can only be edited in Draft status, not '{Status}'.");
        }

        if (pickupWindowEndUtc <= pickupWindowStartUtc)
        {
            throw new ArgumentException("Pickup window end must be strictly after pickup window start.", nameof(pickupWindowEndUtc));
        }

        if (pickupWindowEndUtc <= utcNow)
        {
            throw new ArgumentException("Pickup window end must be in the future.", nameof(pickupWindowEndUtc));
        }

        if (expiresAtUtc < pickupWindowEndUtc)
        {
            throw new ArgumentException("Offer expiry cannot be earlier than pickup window end.", nameof(expiresAtUtc));
        }

        if (!double.IsFinite(pickupLatitude) || pickupLatitude < -90d || pickupLatitude > 90d)
        {
            throw new ArgumentOutOfRangeException(nameof(pickupLatitude), pickupLatitude, "Latitude must be a finite number between -90 and 90.");
        }

        if (!double.IsFinite(pickupLongitude) || pickupLongitude < -180d || pickupLongitude > 180d)
        {
            throw new ArgumentOutOfRangeException(nameof(pickupLongitude), pickupLongitude, "Longitude must be a finite number between -180 and 180.");
        }

        PickupWindowStartUtc = pickupWindowStartUtc;
        PickupWindowEndUtc = pickupWindowEndUtc;
        ExpiresAtUtc = expiresAtUtc;
        PickupAddress = ValidateRequiredLocationField(pickupAddress, 300, nameof(pickupAddress));
        PickupCity = ValidateRequiredLocationField(pickupCity, 100, nameof(pickupCity));
        PickupDistrict = ValidateRequiredLocationField(pickupDistrict, 100, nameof(pickupDistrict));
        PickupLatitude = pickupLatitude;
        PickupLongitude = pickupLongitude;
        PickupLocation = new Point(pickupLongitude, pickupLatitude) { SRID = 4326 };
        Touch(utcNow);
    }

    public void UpdateDraftDetails(
        string title,
        string description,
        FoodCategory category,
        MeasurementUnit unit,
        decimal totalQuantity,
        DateTimeOffset utcNow)
    {
        if (Status != FoodOfferStatus.Draft)
        {
            throw new InvalidOperationException(
                $"Offer details can only be edited in Draft status, not '{Status}'.");
        }

        Title = ValidateTitle(title);
        Description = ValidateDescription(description);
        FoodCategoryUnitCatalog.ValidateCompatibility(category, unit);
        ValidatePositiveQuantity(totalQuantity, nameof(totalQuantity));

        Category = category;
        Unit = unit;
        TotalQuantity = totalQuantity;
        Touch(utcNow);
    }

    public void SetSafetyDetails(
        StorageCondition storageCondition,
        string allergenInfo,
        string? handlingNotes,
        DateTimeOffset? preparedAtUtc,
        DateTimeOffset bestBeforeUtc,
        bool donorSafetyAttestationConfirmed,
        DateTimeOffset utcNow)
    {
        if (Status != FoodOfferStatus.Draft)
        {
            throw new InvalidOperationException(
                $"Safety details can only be edited in Draft status, not '{Status}'.");
        }

        if (!Enum.IsDefined(storageCondition))
        {
            throw new ArgumentOutOfRangeException(nameof(storageCondition), storageCondition, "Unsupported storage condition.");
        }

        var trimmedAllergens = ValidateRequiredLocationField(allergenInfo, 500, nameof(allergenInfo));
        string? trimmedHandling = null;
        if (!string.IsNullOrWhiteSpace(handlingNotes))
        {
            trimmedHandling = ValidateRequiredLocationField(handlingNotes, 1000, nameof(handlingNotes));
        }

        if (bestBeforeUtc <= utcNow)
        {
            throw new ArgumentException("Best-before timestamp must be in the future.", nameof(bestBeforeUtc));
        }

        if (preparedAtUtc.HasValue)
        {
            if (preparedAtUtc.Value > utcNow)
            {
                throw new ArgumentException("Prepared timestamp cannot be in the future.", nameof(preparedAtUtc));
            }

            if (bestBeforeUtc <= preparedAtUtc.Value)
            {
                throw new ArgumentException("Best-before timestamp must be after prepared timestamp.", nameof(bestBeforeUtc));
            }
        }

        StorageCondition = storageCondition;
        AllergenInfo = trimmedAllergens;
        HandlingNotes = trimmedHandling;
        PreparedAtUtc = preparedAtUtc;
        BestBeforeUtc = bestBeforeUtc;
        DonorSafetyAttestationConfirmed = donorSafetyAttestationConfirmed;
        Touch(utcNow);
    }

    private static string ValidateRequiredLocationField(string value, int maxLength, string paramName)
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

    private void SyncActiveStatusFromQuantities()
    {
        if (Status is not (FoodOfferStatus.Published or FoodOfferStatus.PartiallyReserved or FoodOfferStatus.FullyReserved))
        {
            return;
        }

        if (CollectedQuantity == TotalQuantity)
        {
            Status = FoodOfferStatus.Completed;
        }
        else if (AvailableQuantity == 0m && ReservedQuantity > 0m)
        {
            Status = FoodOfferStatus.FullyReserved;
        }
        else if (ReservedQuantity > 0m || CollectedQuantity > 0m)
        {
            Status = FoodOfferStatus.PartiallyReserved;
        }
        else
        {
            Status = FoodOfferStatus.Published;
        }
    }

    public void ValidateQuantityInvariants()
    {
        ValidatePositiveQuantity(TotalQuantity, nameof(TotalQuantity));

        if (ReservedQuantity < 0m)
        {
            throw new InvalidOperationException("Reserved quantity cannot be negative.");
        }

        if (CollectedQuantity < 0m)
        {
            throw new InvalidOperationException("Collected quantity cannot be negative.");
        }

        if (ReservedQuantity + CollectedQuantity > TotalQuantity)
        {
            throw new InvalidOperationException("Allocated quantity exceeds total offer quantity.");
        }
    }

    private void Touch(DateTimeOffset utcNow)
    {
        ConcurrencyVersion++;
        UpdatedAtUtc = utcNow;
    }

    private static string ValidateTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentException("Offer title is required.", nameof(title));
        }

        var trimmed = title.Trim();
        if (trimmed.Length < MinTitleLength || trimmed.Length > MaxTitleLength)
        {
            throw new ArgumentException(
                $"Offer title must be between {MinTitleLength} and {MaxTitleLength} characters.",
                nameof(title));
        }

        return trimmed;
    }

    private static string ValidateDescription(string? description)
    {
        var trimmed = description?.Trim() ?? string.Empty;
        if (trimmed.Length > MaxDescriptionLength)
        {
            throw new ArgumentException(
                $"Offer description cannot exceed {MaxDescriptionLength} characters.",
                nameof(description));
        }

        return trimmed;
    }

    private static void ValidatePositiveQuantity(decimal value, string paramName)
    {
        if (value <= 0m)
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Quantity must be strictly positive.");
        }

        if (decimal.Round(value, QuantityScale) != value)
        {
            throw new ArgumentException(
                $"Quantity cannot have more than {QuantityScale} decimal places.",
                paramName);
        }
    }
}
