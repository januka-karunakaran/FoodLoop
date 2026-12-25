using System.ComponentModel.DataAnnotations;
using FoodLoop.Modules.Notifications.Application;
using FoodLoop.Modules.Notifications.Options;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FoodLoop.UnitTests;

public sealed class NotificationsEmailAdapterTests
{
    private sealed class FakeEmailLookup(Guid accountId, string? email) : IUserEmailLookup
    {
        public Task<string?> GetEmailByAccountIdAsync(Guid id, CancellationToken cancellationToken)
            => Task.FromResult(id == accountId ? email : null);
    }

    private sealed class FailingTransport : INotificationEmailTransport
    {
        public Task SendAsync(NotificationEmailMessage message, CancellationToken cancellationToken)
            => throw new InvalidOperationException("SMTP gateway timeout");
    }

    [Fact]
    public void NotificationEmailOptions_ValidatesSafeDefaultsAndSmtpRequirements()
    {
        var defaults = new NotificationEmailOptions();
        var defaultResults = defaults.Validate(new ValidationContext(defaults)).ToList();
        Assert.Empty(defaultResults);

        var badSmtp = new NotificationEmailOptions { Provider = NotificationEmailOptions.SmtpProvider, SmtpHost = null };
        var badResults = badSmtp.Validate(new ValidationContext(badSmtp)).ToList();
        Assert.NotEmpty(badResults);
    }

    [Fact]
    public async Task NotificationEmailDispatcher_UsesLocalFakeTransport_AndHandlesProviderFailureSafely()
    {
        var accountId = Guid.NewGuid();
        var lookup = new FakeEmailLookup(accountId, "recipient@foodloop.lk");

        // 1. LocalFake transport captures message
        var fakeTransport = new LocalFakeNotificationEmailTransport(NullLogger<LocalFakeNotificationEmailTransport>.Instance);
        var okDispatcher = new NotificationEmailDispatcher(lookup, fakeTransport, NullLogger<NotificationEmailDispatcher>.Instance);

        var ok = await okDispatcher.DispatchToAccountAsync(
            accountId,
            NotificationEventType.ClaimAccepted,
            "Claim Accepted",
            "Your claim was accepted.",
            CancellationToken.None);
        Assert.True(ok.IsSuccess);
        Assert.Single(fakeTransport.SentMessages);

        // 2. Missing recipient email -> notifications.recipient_email_not_found
        var missing = await okDispatcher.DispatchToAccountAsync(
            Guid.NewGuid(),
            NotificationEventType.ClaimAccepted,
            "Subject",
            "Body",
            CancellationToken.None);
        Assert.True(missing.IsFailure);
        Assert.Equal("notifications.recipient_email_not_found", missing.Error.Code);

        // 3. Provider failure returns structured error without throwing
        var failingDispatcher = new NotificationEmailDispatcher(lookup, new FailingTransport(), NullLogger<NotificationEmailDispatcher>.Instance);
        var failed = await failingDispatcher.DispatchToAccountAsync(
            accountId,
            NotificationEventType.ClaimAccepted,
            "Claim Accepted",
            "Body",
            CancellationToken.None);
        Assert.True(failed.IsFailure);
        Assert.Equal("notifications.email_provider_error", failed.Error.Code);
    }
}
