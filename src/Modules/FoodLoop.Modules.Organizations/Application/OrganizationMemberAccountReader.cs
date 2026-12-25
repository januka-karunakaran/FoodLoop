using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Organizations.Application;

/// <summary>
/// Resolves active member account IDs for an organization for reminder/notification fan-out.
/// </summary>
public sealed class OrganizationMemberAccountReader(OrganizationsDbContext dbContext) : IOrganizationMemberAccountReader
{
    public async Task<IReadOnlyList<Guid>> GetActiveMemberAccountIdsAsync(
        Guid organizationId,
        CancellationToken cancellationToken)
        => await dbContext.Memberships
            .AsNoTracking()
            .Where(m => m.OrganizationId == organizationId && m.Status == MembershipStatus.Active)
            .Select(m => m.AccountId)
            .Distinct()
            .ToListAsync(cancellationToken);
}
