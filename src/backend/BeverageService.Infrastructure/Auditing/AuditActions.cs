namespace BeverageService.Infrastructure.Auditing;

public static class AuditActions
{
    public const string SessionOpened = "SessionOpened";
    public const string OrderSubmitted = "OrderSubmitted";
    public const string OrderTaken = "OrderTaken";
    public const string OrderDelivered = "OrderDelivered";
    public const string InterventionRequested = "InterventionRequested";
    public const string InterventionResolved = "InterventionResolved";
    public const string SessionClosed = "SessionClosed";
    public const string TableAssigned = "TableAssigned";
    public const string TableReassigned = "TableReassigned";
    public const string OrderResponsibilityTransferred = "OrderResponsibilityTransferred";
    public const string ScheduleLocked = "ScheduleLocked";
}
