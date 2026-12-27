using FoodLoop.Modules.Notifications.Application;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class NotificationsTemplatesAndObservabilityTests
{
    [Fact]
    public void NotificationTemplateCatalog_RendersAccessiblePlainTextForAllEventTypes()
    {
        var allTypes = Enum.GetValues<NotificationEventType>();
        Assert.NotEmpty(allTypes);

        foreach (var eventType in allTypes)
        {
            var rendered = NotificationTemplateCatalog.Render(eventType, "Colombo Bakery Loaves");
            Assert.False(string.IsNullOrWhiteSpace(rendered.Title));
            Assert.False(string.IsNullOrWhiteSpace(rendered.Body));
            Assert.DoesNotContain("<script", rendered.Body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<html", rendered.Body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("@", rendered.Body);
        }

        // HandoverCompleted explicitly states FoodLoop does not certify food safety
        var handover = NotificationTemplateCatalog.Render(NotificationEventType.HandoverCompleted, "Pickup #1");
        Assert.Contains("does not certify food safety", handover.Body, StringComparison.OrdinalIgnoreCase);
        Assert.True(handover.IsMandatory);
    }
}
