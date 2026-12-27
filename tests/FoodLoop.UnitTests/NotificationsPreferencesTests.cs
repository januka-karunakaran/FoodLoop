using FoodLoop.Modules.Notifications.Application;
using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class NotificationsPreferencesTests
{
    private sealed class InMemoryPrefRepo : INotificationPreferenceRepository
    {
        public Dictionary<Guid, NotificationPreference> Store { get; } = [];

        public Task<NotificationPreference?> FindByAccountIdAsync(Guid accountId, CancellationToken cancellationToken)
            => Task.FromResult(Store.TryGetValue(accountId, out var p) ? p : null);

        public Task SaveAsync(NotificationPreference preference, bool isNew, CancellationToken cancellationToken)
        {
            Store[preference.AccountId] = preference;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<NotificationPreference>> ListMatchingSubscribersAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<NotificationPreference>>(Store.Values.Where(p => p.SavedSearchEnabled).ToList());
    }

    [Fact]
    public async Task PreferencesService_ValidatesSavedSearchBounds_AndPreservesMandatoryEvents()
    {
        var accountId = Guid.NewGuid();
        var repo = new InMemoryPrefRepo();
        var service = new NotificationPreferenceService(repo, TimeProvider.System);

        // 1. Default preferences returned
        var def = await service.GetMyPreferencesAsync(accountId, CancellationToken.None);
        Assert.True(def.IsSuccess);
        Assert.True(def.Value.EmailOptIn);
        Assert.False(def.Value.SavedSearchEnabled);

        // 2. Partial coordinates rejected
        var badCoords = await service.UpdateMyPreferencesAsync(
            accountId,
            new UpdateNotificationPreferencesRequest(false, false, true, "BakeryAndPastry", 6.9271, null, 10d),
            CancellationToken.None);
        Assert.True(badCoords.IsFailure);
        Assert.Equal("notifications.invalid_coordinates", badCoords.Error.Code);

        // 3. Opt out of non-critical email + enable saved search
        var updated = await service.UpdateMyPreferencesAsync(
            accountId,
            new UpdateNotificationPreferencesRequest(false, true, true, "BakeryAndPastry", 6.9271, 79.8612, 15d),
            CancellationToken.None);
        Assert.True(updated.IsSuccess);
        Assert.False(updated.Value.EmailOptIn);
        Assert.True(updated.Value.SavedSearchEnabled);

        // 4. Non-mandatory MatchingOfferPublished respects EmailOptIn=false; mandatory ClaimAccepted is ALWAYS preserved
        Assert.False(await service.ShouldDeliverEmailAsync(accountId, NotificationEventType.MatchingOfferPublished, false, CancellationToken.None));
        Assert.True(await service.ShouldDeliverEmailAsync(accountId, NotificationEventType.ClaimAccepted, false, CancellationToken.None));
        Assert.True(await service.ShouldDeliverEmailAsync(accountId, NotificationEventType.OrganizationSuspended, false, CancellationToken.None));
    }
}
