using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Notifications.Application;

public sealed record RenderedNotificationTemplate(
    NotificationEventType EventType,
    string Title,
    string Body,
    bool IsMandatory);

/// <summary>
/// Accessible plain-text notification templates covering every FoodLoop domain event type.
/// </summary>
public static class NotificationTemplateCatalog
{
    public static RenderedNotificationTemplate Render(NotificationEventType eventType, string? detail = null)
    {
        var context = string.IsNullOrWhiteSpace(detail) ? "your FoodLoop activity" : detail.Trim();
        var (title, body) = eventType switch
        {
            NotificationEventType.ClaimSubmitted => (
                "New surplus food claim submitted",
                $"A verified recipient organization submitted a claim for {context}. Review and respond in FoodLoop."),
            NotificationEventType.ClaimAccepted => (
                "Claim accepted — pickup ready to schedule",
                $"Your claim for {context} was accepted. Schedule pickup and verify donor-declared handling instructions before handover."),
            NotificationEventType.ClaimRejected => (
                "Claim was not accepted",
                $"Your claim for {context} was declined by the donor organization. Check FoodLoop for other available surplus listings."),
            NotificationEventType.ClaimCancelled => (
                "Claim cancelled",
                $"The claim for {context} has been cancelled and reserved inventory has been released."),
            NotificationEventType.ReservationExpiringSoon => (
                "Reservation expiring soon",
                $"Your reserved claim for {context} is approaching its pickup deadline. Complete collection before expiry."),
            NotificationEventType.ReservationExpired => (
                "Reservation expired",
                $"The reservation for {context} expired before collection and has been released."),
            NotificationEventType.PickupScheduled => (
                "Pickup window scheduled",
                $"Pickup has been scheduled for {context}. Confirm collector assignment and arrive within the agreed window."),
            NotificationEventType.CollectorAssigned => (
                "Collector assigned to pickup",
                $"A collector has been assigned for {context}. Use the in-app pickup code at handover."),
            NotificationEventType.CollectorEnRoute => (
                "Collector is en route",
                $"The assigned collector is on the way for {context}."),
            NotificationEventType.CollectorArrived => (
                "Collector has arrived",
                $"The assigned collector has arrived at the pickup location for {context}. Verify the one-time pickup code."),
            NotificationEventType.HandoverCompleted => (
                "Handover completed",
                $"Surplus food handover for {context} has been confirmed by both parties. FoodLoop does not certify food safety; inspect items per your organization's policy."),
            NotificationEventType.IssueReported => (
                "Issue report submitted",
                $"An issue report was recorded for {context}. Our moderation team will review it."),
            NotificationEventType.ModerationActionTaken => (
                "Moderation update",
                $"A moderation review action was recorded for {context}."),
            NotificationEventType.OfferModerationRemoved => (
                "Offer removed by moderation",
                $"The listing {context} was removed by platform moderation. Active uncollected reservations have been released."),
            NotificationEventType.OrganizationSuspended => (
                "Organization marketplace access suspended",
                $"Marketplace access for {context} has been suspended. Contact support or review moderation notices."),
            NotificationEventType.OrganizationReinstated => (
                "Organization marketplace access reinstated",
                $"Marketplace eligibility for {context} has been reinstated."),
            NotificationEventType.MatchingOfferPublished => (
                "New surplus food match near your saved search",
                $"A new surplus listing matching your saved preferences is available in {context}."),
            _ => throw new ArgumentOutOfRangeException(nameof(eventType), eventType, "Unsupported notification event type.")
        };

        return new RenderedNotificationTemplate(
            eventType,
            title,
            body,
            NotificationMessage.IsMandatoryByPolicy(eventType));
    }
}
