using System.ComponentModel.DataAnnotations;

namespace FoodLoop.Modules.Notifications.Options;

/// <summary>
/// Safe email transport configuration for the Notifications module (defaults to LocalFake in non-production environments).
/// </summary>
public sealed class NotificationEmailOptions : IValidatableObject
{
    public const string SectionName = "NotificationsEmail";
    public const string LocalFakeProvider = "LocalFake";
    public const string SmtpProvider = "Smtp";

    [Required]
    public string Provider { get; set; } = LocalFakeProvider;

    [Required, EmailAddress]
    public string FromAddress { get; set; } = "noreply@foodloop.local";

    [Required]
    public string FromName { get; set; } = "FoodLoop";

    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public bool UseSsl { get; set; } = true;
    public string? Username { get; set; }
    public string? Password { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Provider.Equals(LocalFakeProvider, StringComparison.OrdinalIgnoreCase)
            && !Provider.Equals(SmtpProvider, StringComparison.OrdinalIgnoreCase))
        {
            yield return new ValidationResult(
                $"Provider must be '{LocalFakeProvider}' or '{SmtpProvider}'.",
                [nameof(Provider)]);
        }

        if (Provider.Equals(SmtpProvider, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(SmtpHost))
            {
                yield return new ValidationResult("SmtpHost is required when Provider is Smtp.", [nameof(SmtpHost)]);
            }

            if (SmtpPort is < 1 or > 65535)
            {
                yield return new ValidationResult("SmtpPort must be between 1 and 65535.", [nameof(SmtpPort)]);
            }
        }
    }
}
