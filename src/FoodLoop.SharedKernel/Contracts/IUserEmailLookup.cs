namespace FoodLoop.SharedKernel.Contracts;

/// <summary>
/// Cross-module contract to resolve a user's verified email address for notification delivery.
/// </summary>
public interface IUserEmailLookup
{
    Task<string?> GetEmailByAccountIdAsync(
        Guid accountId,
        CancellationToken cancellationToken);
}
