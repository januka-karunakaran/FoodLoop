using Microsoft.Extensions.Logging;

namespace FoodLoop.Modules.Identity.Application;

/// <summary>
/// Abstraction for dispatching account email verification tokens.
/// </summary>
public interface IEmailVerificationSender
{
    Task SendVerificationAsync(
        Guid userAccountId,
        string email,
        string rawToken,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken);
}

/// <summary>
/// Safe default verification sender that logs dispatch metadata without logging raw secrets.
/// </summary>
public sealed class LoggingEmailVerificationSender(ILogger<LoggingEmailVerificationSender> logger)
    : IEmailVerificationSender
{
    public Task SendVerificationAsync(
        Guid userAccountId,
        string email,
        string rawToken,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken)
    {
        _ = email;
        _ = rawToken;
        logger.LogInformation(
            "Email verification token dispatched for AccountId {AccountId} expiring at {ExpiresAtUtc}.",
            userAccountId,
            expiresAtUtc);
        return Task.CompletedTask;
    }
}
