using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Identity.Application;

/// <summary>
/// Looks up a user's email address from IdentityDbContext without exposing credentials or tokens.
/// </summary>
public sealed class UserEmailLookup(IdentityDbContext dbContext) : IUserEmailLookup
{
    public Task<string?> GetEmailByAccountIdAsync(
        Guid accountId,
        CancellationToken cancellationToken)
        => dbContext.UserAccounts
            .AsNoTracking()
            .Where(u => u.Id == accountId)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(cancellationToken);
}
