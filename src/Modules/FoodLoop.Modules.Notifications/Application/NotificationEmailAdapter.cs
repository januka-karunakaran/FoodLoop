using System.Collections.Concurrent;
using System.Net;
using System.Net.Mail;
using FoodLoop.Modules.Notifications.Options;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FoodLoop.Modules.Notifications.Application;

public sealed record NotificationEmailMessage(
    string ToAddress,
    string Subject,
    string Body,
    NotificationEventType EventType);

public interface INotificationEmailTransport
{
    Task SendAsync(NotificationEmailMessage message, CancellationToken cancellationToken);
}

public interface INotificationEmailDispatcher
{
    Task<Result> DispatchToAccountAsync(
        Guid recipientAccountId,
        NotificationEventType eventType,
        string subject,
        string body,
        CancellationToken cancellationToken);
}

/// <summary>
/// Local fake email transport for development and testing (never sends real network mail).
/// </summary>
public sealed class LocalFakeNotificationEmailTransport(
    ILogger<LocalFakeNotificationEmailTransport> logger) : INotificationEmailTransport
{
    public ConcurrentQueue<NotificationEmailMessage> SentMessages { get; } = new();

    public Task SendAsync(NotificationEmailMessage message, CancellationToken cancellationToken)
    {
        SentMessages.Enqueue(message);
        logger.LogInformation(
            "LocalFake email transport recorded {EventType} notification (subject length={SubjectLength}).",
            message.EventType,
            message.Subject.Length);
        return Task.CompletedTask;
    }
}

/// <summary>
/// SMTP email transport using <see cref="NotificationEmailOptions"/>.
/// </summary>
public sealed class SmtpNotificationEmailTransport(
    IOptions<NotificationEmailOptions> options) : INotificationEmailTransport
{
    public async Task SendAsync(NotificationEmailMessage message, CancellationToken cancellationToken)
    {
        var opts = options.Value;
        using var client = new SmtpClient(opts.SmtpHost, opts.SmtpPort)
        {
            EnableSsl = opts.UseSsl
        };

        if (!string.IsNullOrWhiteSpace(opts.Username))
        {
            client.Credentials = new NetworkCredential(opts.Username, opts.Password);
        }

        using var mail = new MailMessage
        {
            From = new MailAddress(opts.FromAddress, opts.FromName),
            Subject = message.Subject,
            Body = message.Body,
            IsBodyHtml = false
        };
        mail.To.Add(message.ToAddress);

        await client.SendMailAsync(mail, cancellationToken);
    }
}

/// <summary>
/// Resolves recipient email addresses and dispatches notifications via configured email transport with failure isolation.
/// </summary>
public sealed class NotificationEmailDispatcher(
    IUserEmailLookup emailLookup,
    INotificationEmailTransport transport,
    ILogger<NotificationEmailDispatcher> logger) : INotificationEmailDispatcher
{
    public async Task<Result> DispatchToAccountAsync(
        Guid recipientAccountId,
        NotificationEventType eventType,
        string subject,
        string body,
        CancellationToken cancellationToken)
    {
        if (recipientAccountId == Guid.Empty)
        {
            return Result.Failure(new Error("notifications.invalid_recipient", "RecipientAccountId is required."));
        }

        var email = await emailLookup.GetEmailByAccountIdAsync(recipientAccountId, cancellationToken);
        if (string.IsNullOrWhiteSpace(email))
        {
            return Result.Failure(new Error("notifications.recipient_email_not_found", "Recipient email address was not found."));
        }

        try
        {
            await transport.SendAsync(new NotificationEmailMessage(email, subject, body, eventType), cancellationToken);
            return Result.Success();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Email provider failed while delivering {EventType} notification to account {AccountId}.",
                eventType,
                recipientAccountId);

            return Result.Failure(new Error(
                "notifications.email_provider_error",
                "Email provider failed to deliver notification."));
        }
    }
}
