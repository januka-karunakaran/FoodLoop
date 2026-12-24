using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.Modules.Offers.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Api.Services;

public sealed record OfferInventoryDiscrepancy(
    Guid OfferId,
    decimal TotalQuantity,
    decimal OfferReservedQuantity,
    decimal ActiveClaimReservedQuantity,
    decimal OfferCollectedQuantity,
    string Issue);

public sealed record InventoryReconciliationReport(
    int CheckedOffersCount,
    int DiscrepancyCount,
    IReadOnlyList<OfferInventoryDiscrepancy> Discrepancies,
    DateTimeOffset CheckedAtUtc);

public interface IInventoryReconciliationService
{
    Task<InventoryReconciliationReport> DiagnoseAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Compares offer inventory counters against active claim reservations to detect conservation drift.
/// </summary>
public sealed class InventoryReconciliationService(
    OffersDbContext offersDb,
    ClaimsDbContext claimsDb,
    TimeProvider timeProvider) : IInventoryReconciliationService
{
    public async Task<InventoryReconciliationReport> DiagnoseAsync(CancellationToken cancellationToken)
    {
        var offers = await offersDb.FoodOffers
            .AsNoTracking()
            .Select(o => new
            {
                o.Id,
                o.TotalQuantity,
                o.ReservedQuantity,
                o.CollectedQuantity
            })
            .ToListAsync(cancellationToken);

        var activeReservationsByOffer = await claimsDb.InventoryReservations
            .AsNoTracking()
            .Where(r => r.Status == ReservationStatus.Active)
            .GroupBy(r => r.OfferId)
            .Select(g => new { OfferId = g.Key, Sum = g.Sum(x => x.ReservedQuantity) })
            .ToDictionaryAsync(x => x.OfferId, x => x.Sum, cancellationToken);

        var discrepancies = new List<OfferInventoryDiscrepancy>();

        foreach (var offer in offers)
        {
            var activeSum = activeReservationsByOffer.GetValueOrDefault(offer.Id, 0m);
            if (offer.ReservedQuantity < 0m || offer.ReservedQuantity + offer.CollectedQuantity > offer.TotalQuantity)
            {
                discrepancies.Add(new OfferInventoryDiscrepancy(
                    offer.Id,
                    offer.TotalQuantity,
                    offer.ReservedQuantity,
                    activeSum,
                    offer.CollectedQuantity,
                    "Offer quantity conservation invariant violated."));
                continue;
            }

            if (offer.ReservedQuantity != activeSum)
            {
                discrepancies.Add(new OfferInventoryDiscrepancy(
                    offer.Id,
                    offer.TotalQuantity,
                    offer.ReservedQuantity,
                    activeSum,
                    offer.CollectedQuantity,
                    $"Offer ReservedQuantity ({offer.ReservedQuantity}) differs from active claim reservations sum ({activeSum})."));
            }
        }

        return new InventoryReconciliationReport(
            offers.Count,
            discrepancies.Count,
            discrepancies,
            timeProvider.GetUtcNow());
    }
}
