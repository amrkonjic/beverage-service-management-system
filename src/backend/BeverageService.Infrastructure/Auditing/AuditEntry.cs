namespace BeverageService.Infrastructure.Auditing;

public sealed class AuditEntry
{
    private AuditEntry()
    {
    }

    public AuditEntry(
        Guid id,
        DateTimeOffset occurredAt,
        Guid? actorEmployeeId,
        string entityType,
        Guid entityId,
        Guid? tableId,
        string action,
        string? details)
    {
        Id = id;
        OccurredAt = occurredAt;
        ActorEmployeeId = actorEmployeeId;
        EntityType = entityType;
        EntityId = entityId;
        TableId = tableId;
        Action = action;
        Details = details;
    }

    public Guid Id { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public Guid? ActorEmployeeId { get; private set; }

    public string EntityType { get; private set; } = string.Empty;

    public Guid EntityId { get; private set; }

    public Guid? TableId { get; private set; }

    public string Action { get; private set; } = string.Empty;

    public string? Details { get; private set; }
}
