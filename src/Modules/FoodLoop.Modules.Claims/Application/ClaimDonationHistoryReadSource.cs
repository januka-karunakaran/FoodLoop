using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Claims.Application;

/// <summary>
/// Claims-backed implementation of <see cref="IDonationHistoryReadSource"/> providing paged donor and recipient donation histories.
/// </summary>
public sealed class ClaimDonationHistoryReadSource(ClaimsDbContext dbContext) : IDonationHistoryReadSource
{
    public Task<PagedDonationHistoryResponse> GetDonorHistoryAsync(
        Guid donorOrganizationId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        return QueryHistoryAsync(
            dbContext.Claims.AsNoTracking().Where(c => c.DonorOrganizationId == donorOrganizationId),
            page,
            pageSize,
            cancellationToken);
    }

    public Task<PagedDonationHistoryResponse> GetRecipientHistoryAsync(
        Guid recipientOrganizationId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        return QueryHistoryAsync(
            dbContext.Claims.AsNoTracking().Where(c => c.RecipientOrganizationId == recipientOrganizationId),
            page,
            pageSize,
            cancellationToken);
    }

    private static async Task<PagedDonationHistoryResponse> QueryHistoryAsync(
        IQueryable<Claim> query,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderByDescending(c => c.CreatedAtUtc)
            .ThenByDescending(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new DonationHistoryItemDto(
                c.Id,
                c.OfferId,
                c.DonorOrganizationId,
                c.RecipientOrganizationId,
                c.Status.ToString(),
                c.ClaimedQuantity,
                c.UnitCode,
                c.PickupDeadlineUtc,
                c.CollectedAtUtc,
                c.CreatedAtUtc))
            .ToListAsync(cancellationToken);

        return new PagedDonationHistoryResponse(items, page, pageSize, totalCount);
    }
}
