using Microsoft.Extensions.Logging;

namespace FoodLoop.Modules.Identity.Application;

/// <summary>
/// Abstraction for dispatching password reset tokens.
/// </summary>
public interface IPasswordResetSender
{
    Task SendResetAsync(
        Guid userAccountId,
        string email,
        string rawToken,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken);
}

/// <summary>
/// Safe default password reset sender that logs dispatch metadata without logging raw secrets.
/// </summary>
public sealed class LoggingPasswordResetSender(ILogger<LoggingPasswordResetSender> logger)
    : IPasswordResetSender
{
    public Task SendResetAsync(
        Guid userAccountId,
        string email,
        string rawToken,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken)
    {
        _ = email;
        _ = rawToken;
        logger.LogInformation(
            "Password reset token dispatched for AccountId {AccountId} expiring at {ExpiresAtUtc}.",
            userAccountId,
            expiresAtUtc);
        return Task.CompletedTask;
    }
}
