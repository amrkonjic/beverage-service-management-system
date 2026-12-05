using BeverageService.Infrastructure.Persistence;

namespace BeverageService.Infrastructure.Auditing;

public sealed class AuditTrailWriter(
    BsmsDbContext dbContext,
    TimeProvider timeProvider)
{
    public void Add(
        Guid? actorEmployeeId,
        string entityType,
        Guid entityId,
        Guid? tableId,
        string action,
        string? details = null)
    {
        dbContext.AuditEntries.Add(new AuditEntry(
            Guid.NewGuid(),
            timeProvider.GetUtcNow(),
            actorEmployeeId,
            entityType,
            entityId,
            tableId,
            action,
            details));
    }
}
