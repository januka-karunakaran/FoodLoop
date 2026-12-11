using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;

namespace FoodLoop.Modules.Identity.Application;

public interface IAuthAuditLogger
{
    Task RecordAsync(
        string eventType,
        string outcome,
        Guid? userAccountId = null,
        string? email = null,
        string? detailCode = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Persists privacy-safe authentication audit events in the Identity schema.
/// </summary>
public sealed class AuthAuditLogger(
    IdentityDbContext dbContext,
    TimeProvider timeProvider) : IAuthAuditLogger
{
    public async Task RecordAsync(
        string eventType,
        string outcome,
        Guid? userAccountId = null,
        string? email = null,
        string? detailCode = null,
        CancellationToken cancellationToken = default)
    {
        var entry = AuthAuditEvent.Create(
            eventType,
            outcome,
            timeProvider.GetUtcNow(),
            userAccountId,
            email,
            detailCode);

        dbContext.AuthAuditEvents.Add(entry);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
