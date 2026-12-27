using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.Modules.Notifications.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Notifications.Application;

public sealed record NotificationPreferencesDto(
    Guid AccountId,
    bool EmailOptIn,
    bool RealtimeOptIn,
    bool SavedSearchEnabled,
    string? SavedCategoryFilter,
    double? SavedLatitude,
    double? SavedLongitude,
    double? SavedRadiusKm,
    DateTimeOffset UpdatedAtUtc);

public sealed record UpdateNotificationPreferencesRequest(
    bool EmailOptIn,
    bool RealtimeOptIn,
    bool SavedSearchEnabled,
    string? SavedCategoryFilter = null,
    double? SavedLatitude = null,
    double? SavedLongitude = null,
    double? SavedRadiusKm = null);

public interface INotificationPreferenceRepository
{
    Task<NotificationPreference?> FindByAccountIdAsync(Guid accountId, CancellationToken cancellationToken);

    Task SaveAsync(NotificationPreference preference, bool isNew, CancellationToken cancellationToken);

    Task<IReadOnlyList<NotificationPreference>> ListMatchingSubscribersAsync(CancellationToken cancellationToken);
}

public interface INotificationPreferenceService
{
    Task<Result<NotificationPreferencesDto>> GetMyPreferencesAsync(
        Guid accountId,
        CancellationToken cancellationToken);

    Task<Result<NotificationPreferencesDto>> UpdateMyPreferencesAsync(
        Guid accountId,
        UpdateNotificationPreferencesRequest request,
        CancellationToken cancellationToken);

    Task<bool> ShouldDeliverEmailAsync(
        Guid accountId,
        NotificationEventType eventType,
        bool isMandatory,
        CancellationToken cancellationToken);
}

public sealed class NotificationPreferenceRepository(NotificationsDbContext dbContext) : INotificationPreferenceRepository
{
    public Task<NotificationPreference?> FindByAccountIdAsync(Guid accountId, CancellationToken cancellationToken)
        => dbContext.NotificationPreferences
            .FirstOrDefaultAsync(p => p.AccountId == accountId, cancellationToken);

    public async Task SaveAsync(NotificationPreference preference, bool isNew, CancellationToken cancellationToken)
    {
        if (isNew)
        {
            dbContext.NotificationPreferences.Add(preference);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<NotificationPreference>> ListMatchingSubscribersAsync(CancellationToken cancellationToken)
        => await dbContext.NotificationPreferences
            .AsNoTracking()
            .Where(p => p.SavedSearchEnabled)
            .ToListAsync(cancellationToken);
}

/// <summary>
/// Manages per-user saved search and non-critical notification settings while preserving mandatory events.
/// </summary>
public sealed class NotificationPreferenceService(
    INotificationPreferenceRepository repository,
    TimeProvider timeProvider) : INotificationPreferenceService
{
    public async Task<Result<NotificationPreferencesDto>> GetMyPreferencesAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty)
        {
            return Result.Failure<NotificationPreferencesDto>(
                new Error("notifications.invalid_recipient", "AccountId is required."));
        }

        var existing = await repository.FindByAccountIdAsync(accountId, cancellationToken);
        var pref = existing ?? NotificationPreference.CreateDefault(accountId, timeProvider.GetUtcNow());
        return Result.Success(ToDto(pref));
    }

    public async Task<Result<NotificationPreferencesDto>> UpdateMyPreferencesAsync(
        Guid accountId,
        UpdateNotificationPreferencesRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (accountId == Guid.Empty)
        {
            return Result.Failure<NotificationPreferencesDto>(
                new Error("notifications.invalid_recipient", "AccountId is required."));
        }

        var now = timeProvider.GetUtcNow();
        var existing = await repository.FindByAccountIdAsync(accountId, cancellationToken);
        var isNew = existing is null;
        var pref = existing ?? NotificationPreference.CreateDefault(accountId, now);

        var update = pref.Update(
            request.EmailOptIn,
            request.RealtimeOptIn,
            request.SavedSearchEnabled,
            request.SavedCategoryFilter,
            request.SavedLatitude,
            request.SavedLongitude,
            request.SavedRadiusKm,
            now);

        if (update.IsFailure)
        {
            return Result.Failure<NotificationPreferencesDto>(update.Error);
        }

        await repository.SaveAsync(pref, isNew, cancellationToken);
        return Result.Success(ToDto(pref));
    }

    public async Task<bool> ShouldDeliverEmailAsync(
        Guid accountId,
        NotificationEventType eventType,
        bool isMandatory,
        CancellationToken cancellationToken)
    {
        if (isMandatory || NotificationMessage.IsMandatoryByPolicy(eventType))
        {
            return true;
        }

        var pref = await repository.FindByAccountIdAsync(accountId, cancellationToken);
        return pref is null || pref.AllowsEmailDelivery(eventType, isMandatory);
    }

    private static NotificationPreferencesDto ToDto(NotificationPreference p)
        => new(
            p.AccountId,
            p.EmailOptIn,
            p.RealtimeOptIn,
            p.SavedSearchEnabled,
            p.SavedCategoryFilter,
            p.SavedLatitude,
            p.SavedLongitude,
            p.SavedRadiusKm,
            p.UpdatedAtUtc);
}
