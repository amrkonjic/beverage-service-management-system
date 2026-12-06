namespace BeverageService.Infrastructure.Persistence;

public static class DatabaseIndexNames
{
    public const string OrderTableSessionId = "IX_Orders_TableSessionId";
    public const string OrderIdempotencyKey = "UX_Orders_IdempotencyKey";
    public const string TableNumber = "UX_Tables_Number";
    public const string TablePublicCode = "UX_Tables_PublicCode";
    public const string ActiveTableAssignmentTableId = "UX_TableAssignments_Active_TableId";
    public const string ActiveTableSessionTableId = "UX_TableSessions_Active_TableId";
    public const string AuditEntryEntity = "IX_AuditEntries_EntityType_EntityId";
    public const string AuditEntryOccurredAt = "IX_AuditEntries_OccurredAt";
}
