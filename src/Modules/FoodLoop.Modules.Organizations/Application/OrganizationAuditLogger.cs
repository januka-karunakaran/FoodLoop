using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Persistence;

namespace FoodLoop.Modules.Organizations.Application;

public interface IOrganizationAuditLogger
{
    void Record(
        Guid organizationId,
        OrganizationAuditEventType eventType,
        Guid? actorAccountId,
        string summary);
}

/// <summary>
/// Appends privacy-safe organization audit events to the current OrganizationsDbContext unit of work.
/// </summary>
public sealed class OrganizationAuditLogger(
    OrganizationsDbContext dbContext,
    TimeProvider timeProvider) : IOrganizationAuditLogger
{
    public void Record(
        Guid organizationId,
        OrganizationAuditEventType eventType,
        Guid? actorAccountId,
        string summary)
    {
        var auditEvent = OrganizationAuditEvent.Create(
            organizationId,
            eventType,
            actorAccountId,
            summary,
            timeProvider.GetUtcNow());

        dbContext.AuditEvents.Add(auditEvent);
    }
}
