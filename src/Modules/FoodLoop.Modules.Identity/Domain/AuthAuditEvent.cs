namespace FoodLoop.Modules.Identity.Domain;

/// <summary>
/// Privacy-safe authentication audit event persisted without passwords or tokens.
/// </summary>
public sealed class AuthAuditEvent
{
    private AuthAuditEvent()
    {
    }

    public Guid Id { get; private set; }

    public string EventType { get; private set; } = string.Empty;

    public Guid? UserAccountId { get; private set; }

    public string? EmailMasked { get; private set; }

    public string Outcome { get; private set; } = string.Empty;

    public string? DetailCode { get; private set; }

    public DateTimeOffset OccurredAtUtc { get; private set; }

    public static AuthAuditEvent Create(
        string eventType,
        string outcome,
        DateTimeOffset occurredAtUtc,
        Guid? userAccountId = null,
        string? email = null,
        string? detailCode = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        ArgumentException.ThrowIfNullOrWhiteSpace(outcome);

        return new AuthAuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = eventType,
            UserAccountId = userAccountId,
            EmailMasked = string.IsNullOrWhiteSpace(email) ? null : MaskEmail(email),
            Outcome = outcome,
            DetailCode = detailCode,
            OccurredAtUtc = occurredAtUtc
        };
    }

    public static string MaskEmail(string email)
    {
        var trimmed = email.Trim();
        var atIndex = trimmed.IndexOf('@');
        if (atIndex <= 0 || atIndex == trimmed.Length - 1)
        {
            return "***";
        }

        var local = trimmed[..atIndex];
        var domain = trimmed[(atIndex + 1)..];
        var maskedLocal = local.Length switch
        {
            1 => "*",
            2 => $"{local[0]}*",
            _ => $"{local[0]}***{local[^1]}"
        };

        return $"{maskedLocal}@{domain}";
    }
}
