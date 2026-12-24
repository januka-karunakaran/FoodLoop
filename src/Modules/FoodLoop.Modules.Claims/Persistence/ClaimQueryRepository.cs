using FoodLoop.Modules.Claims.Domain;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Claims.Persistence;

public interface IClaimQueryRepository
{
    Task<Claim?> FindByIdAsync(Guid claimId, CancellationToken cancellationToken);

    Task<(IReadOnlyList<Claim> Items, int TotalCount)> ListByRecipientOrganizationAsync(
        Guid recipientOrganizationId,
        ClaimStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<(IReadOnlyList<Claim> Items, int TotalCount)> ListByDonorOrganizationAsync(
        Guid donorOrganizationId,
        Guid? offerId,
        ClaimStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken);
}

/// <summary>
/// Read-only EF Core repository for organization-scoped claim listing and detail queries.
/// </summary>
public sealed class ClaimQueryRepository(ClaimsDbContext dbContext) : IClaimQueryRepository
{
    public Task<Claim?> FindByIdAsync(Guid claimId, CancellationToken cancellationToken)
        => dbContext.Claims
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == claimId, cancellationToken);

    public async Task<(IReadOnlyList<Claim> Items, int TotalCount)> ListByRecipientOrganizationAsync(
        Guid recipientOrganizationId,
        ClaimStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = dbContext.Claims
            .AsNoTracking()
            .Where(c => c.RecipientOrganizationId == recipientOrganizationId);

        if (status.HasValue)
        {
            query = query.Where(c => c.Status == status.Value);
        }

        return await ExecutePagedAsync(query, page, pageSize, cancellationToken);
    }

    public async Task<(IReadOnlyList<Claim> Items, int TotalCount)> ListByDonorOrganizationAsync(
        Guid donorOrganizationId,
        Guid? offerId,
        ClaimStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = dbContext.Claims
            .AsNoTracking()
            .Where(c => c.DonorOrganizationId == donorOrganizationId);

        if (offerId.HasValue && offerId.Value != Guid.Empty)
        {
            query = query.Where(c => c.OfferId == offerId.Value);
        }

        if (status.HasValue)
        {
            query = query.Where(c => c.Status == status.Value);
        }

        return await ExecutePagedAsync(query, page, pageSize, cancellationToken);
    }

    private static async Task<(IReadOnlyList<Claim> Items, int TotalCount)> ExecutePagedAsync(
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
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }
}
