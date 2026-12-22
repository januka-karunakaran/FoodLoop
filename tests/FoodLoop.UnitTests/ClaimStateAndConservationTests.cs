using FoodLoop.Modules.Claims.Domain;

namespace FoodLoop.UnitTests;

public sealed class ClaimStateAndConservationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ClaimLifecycle_EnforcesValidTransitionsAndTerminalStates()
    {
        var actor = Guid.NewGuid();
        var claim = Claim.CreateReserved(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), actor,
            5m, "Loaf", Now.AddHours(4), Now.AddHours(1), null, null, Now);
        var reservation = InventoryReservation.CreateActive(claim.Id, claim.OfferId, 5m, "Loaf", Now.AddHours(1), Now);

        Assert.True(claim.StartPickup(reservation, actor, Now.AddMinutes(10)).IsSuccess);
        Assert.Equal(ClaimStatus.PickupInProgress, claim.Status);

        Assert.True(claim.MarkCollected(reservation, actor, Now.AddMinutes(20)).IsSuccess);
        Assert.Equal(ClaimStatus.Collected, claim.Status);
        Assert.Equal(ReservationStatus.Consumed, reservation.Status);

        // Terminal state cannot transition again
        var afterCollect = claim.Cancel(reservation, byDonor: false, "Too late", actor, Now.AddMinutes(25));
        Assert.True(afterCollect.IsFailure);
        Assert.Equal("claims.invalid_transition", afterCollect.Error.Code);
    }

    [Fact]
    public void OfferInventoryLedger_ConservesQuantityPerUnitAcrossAllocateReleaseAndCollect()
    {
        var ledger = new OfferInventoryLedger(TotalQuantity: 20.000m, ReservedQuantity: 0m, CollectedQuantity: 0m, UnitCode: "Loaf");
        Assert.True(ledger.IsConserved);
        Assert.Equal(20.000m, ledger.AvailableQuantity);

        // Unit mismatch rejected
        var unitMismatch = ledger.Allocate(5m, "Kilogram");
        Assert.True(unitMismatch.IsFailure);
        Assert.Equal("claims.unit_mismatch", unitMismatch.Error.Code);

        // Allocate 8 Loaf and 7 Loaf
        ledger = ledger.Allocate(8.000m, "Loaf").Value;
        ledger = ledger.Allocate(7.000m, "Loaf").Value;
        Assert.True(ledger.IsConserved);
        Assert.Equal(15.000m, ledger.ReservedQuantity);
        Assert.Equal(5.000m, ledger.AvailableQuantity);

        // Over-allocation rejected
        var overAlloc = ledger.Allocate(5.001m, "Loaf");
        Assert.True(overAlloc.IsFailure);
        Assert.Equal("claims.insufficient_inventory", overAlloc.Error.Code);

        // Collect 8 Loaf, release 7 Loaf
        ledger = ledger.ConsumeForCollection(8.000m, "Loaf").Value;
        Assert.True(ledger.IsConserved);
        Assert.Equal(8.000m, ledger.CollectedQuantity);
        Assert.Equal(7.000m, ledger.ReservedQuantity);
        Assert.Equal(5.000m, ledger.AvailableQuantity);

        ledger = ledger.Release(7.000m, "Loaf").Value;
        Assert.True(ledger.IsConserved);
        Assert.Equal(0m, ledger.ReservedQuantity);
        Assert.Equal(12.000m, ledger.AvailableQuantity);
        Assert.Equal(20.000m, ledger.AvailableQuantity + ledger.ReservedQuantity + ledger.CollectedQuantity);
    }
}
