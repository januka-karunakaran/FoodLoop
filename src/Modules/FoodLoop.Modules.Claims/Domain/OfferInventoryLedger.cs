using FoodLoop.SharedKernel;

namespace FoodLoop.Modules.Claims.Domain;

/// <summary>
/// Immutable per-unit inventory accounting snapshot enforcing exact conservation:
/// TotalQuantity == AvailableQuantity + ReservedQuantity + CollectedQuantity.
/// </summary>
public sealed record OfferInventoryLedger(
    decimal TotalQuantity,
    decimal ReservedQuantity,
    decimal CollectedQuantity,
    string UnitCode)
{
    public decimal AvailableQuantity => TotalQuantity - ReservedQuantity - CollectedQuantity;

    public bool IsConserved =>
        TotalQuantity >= 0m
        && ReservedQuantity >= 0m
        && CollectedQuantity >= 0m
        && (ReservedQuantity + CollectedQuantity) <= TotalQuantity
        && (AvailableQuantity + ReservedQuantity + CollectedQuantity) == TotalQuantity;

    public Result<OfferInventoryLedger> Allocate(decimal quantity, string unitCode)
    {
        var check = ValidateUnitAndPositiveQuantity(quantity, unitCode);
        if (check.IsFailure)
        {
            return Result.Failure<OfferInventoryLedger>(check.Error);
        }

        if (quantity > AvailableQuantity)
        {
            return Result.Failure<OfferInventoryLedger>(new Error(
                "claims.insufficient_inventory",
                $"Requested {quantity} {UnitCode}, but only {AvailableQuantity} {UnitCode} is available."));
        }

        return Result.Success(this with { ReservedQuantity = ReservedQuantity + quantity });
    }

    public Result<OfferInventoryLedger> Release(decimal quantity, string unitCode)
    {
        var check = ValidateUnitAndPositiveQuantity(quantity, unitCode);
        if (check.IsFailure)
        {
            return Result.Failure<OfferInventoryLedger>(check.Error);
        }

        if (quantity > ReservedQuantity)
        {
            return Result.Failure<OfferInventoryLedger>(new Error(
                "claims.release_exceeds_reserved",
                $"Cannot release {quantity} {UnitCode} when only {ReservedQuantity} {UnitCode} is reserved."));
        }

        return Result.Success(this with { ReservedQuantity = ReservedQuantity - quantity });
    }

    public Result<OfferInventoryLedger> ConsumeForCollection(decimal quantity, string unitCode)
    {
        var check = ValidateUnitAndPositiveQuantity(quantity, unitCode);
        if (check.IsFailure)
        {
            return Result.Failure<OfferInventoryLedger>(check.Error);
        }

        if (quantity > ReservedQuantity)
        {
            return Result.Failure<OfferInventoryLedger>(new Error(
                "claims.collection_exceeds_reserved",
                $"Cannot collect {quantity} {UnitCode} when only {ReservedQuantity} {UnitCode} is reserved."));
        }

        return Result.Success(this with
        {
            ReservedQuantity = ReservedQuantity - quantity,
            CollectedQuantity = CollectedQuantity + quantity
        });
    }

    private Result ValidateUnitAndPositiveQuantity(decimal quantity, string unitCode)
    {
        if (string.IsNullOrWhiteSpace(unitCode) || !string.Equals(UnitCode, unitCode.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failure(new Error(
                "claims.unit_mismatch",
                $"Expected unit '{UnitCode}', but received '{unitCode}'."));
        }

        if (quantity <= 0m || decimal.Round(quantity, Claim.QuantityScale) != quantity)
        {
            return Result.Failure(new Error(
                "claims.invalid_quantity",
                "Quantity must be positive with at most 3 decimal places."));
        }

        return Result.Success();
    }
}
