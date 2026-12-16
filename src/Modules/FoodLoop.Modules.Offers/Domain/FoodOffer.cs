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

    public int ConcurrencyVersion { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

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

    public void MarkExpired(DateTimeOffset utcNow) => TransitionTo(FoodOfferStatus.Expired, utcNow);

    public void Cancel(DateTimeOffset utcNow) => TransitionTo(FoodOfferStatus.Cancelled, utcNow);

    public void RemoveByModeration(DateTimeOffset utcNow) => TransitionTo(FoodOfferStatus.RemovedByModeration, utcNow);

    public void Complete(DateTimeOffset utcNow) => TransitionTo(FoodOfferStatus.Completed, utcNow);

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
