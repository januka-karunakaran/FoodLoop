namespace FoodLoop.Modules.Claims.Domain;

public enum ReservationStatus
{
    Active = 1,
    Released = 2,
    Consumed = 3,
    Expired = 4
}

/// <summary>
/// Tracks atomic inventory reservation state tied 1:1 to a claim.
/// </summary>
public sealed class InventoryReservation
{
    public Guid Id { get; private set; }
    public Guid ClaimId { get; private set; }
    public Guid OfferId { get; private set; }
    public decimal ReservedQuantity { get; private set; }
    public string UnitCode { get; private set; } = string.Empty;
    public ReservationStatus Status { get; private set; }
    public DateTimeOffset ExpiresAtUtc { get; private set; }
    public DateTimeOffset? ReleasedAtUtc { get; private set; }
    public DateTimeOffset? ConsumedAtUtc { get; private set; }
    public long ConcurrencyVersion { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    private InventoryReservation()
    {
    }

    public static InventoryReservation CreateActive(
        Guid claimId,
        Guid offerId,
        decimal reservedQuantity,
        string unitCode,
        DateTimeOffset expiresAtUtc,
        DateTimeOffset utcNow)
    {
        if (claimId == Guid.Empty)
        {
            throw new ArgumentException("ClaimId is required.", nameof(claimId));
        }

        if (offerId == Guid.Empty)
        {
            throw new ArgumentException("OfferId is required.", nameof(offerId));
        }

        if (reservedQuantity <= 0m || decimal.Round(reservedQuantity, Claim.QuantityScale) != reservedQuantity)
        {
            throw new ArgumentOutOfRangeException(nameof(reservedQuantity), "Reserved quantity must be positive with at most 3 decimal places.");
        }

        if (string.IsNullOrWhiteSpace(unitCode))
        {
            throw new ArgumentException("UnitCode is required.", nameof(unitCode));
        }

        return new InventoryReservation
        {
            Id = Guid.NewGuid(),
            ClaimId = claimId,
            OfferId = offerId,
            ReservedQuantity = reservedQuantity,
            UnitCode = unitCode.Trim(),
            Status = ReservationStatus.Active,
            ExpiresAtUtc = expiresAtUtc,
            ConcurrencyVersion = 1,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
    }

    internal void ReduceReservedQuantity(decimal newQuantity, DateTimeOffset utcNow)
    {
        if (newQuantity <= 0m || newQuantity > ReservedQuantity || decimal.Round(newQuantity, Claim.QuantityScale) != newQuantity)
        {
            throw new ArgumentOutOfRangeException(nameof(newQuantity), "New reserved quantity must be positive and cannot exceed current reserved quantity.");
        }

        ReservedQuantity = newQuantity;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
    }

    internal void MarkReleased(DateTimeOffset utcNow)
    {
        Status = ReservationStatus.Released;
        ReleasedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
    }

    internal void MarkExpired(DateTimeOffset utcNow)
    {
        Status = ReservationStatus.Expired;
        ReleasedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
    }

    internal void MarkConsumed(DateTimeOffset utcNow)
    {
        Status = ReservationStatus.Consumed;
        ConsumedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
    }
}
