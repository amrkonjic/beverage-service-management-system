namespace BeverageService.Domain;

public class TableSession
{
    private TableSession(Guid tableId, DateTimeOffset openedAt)
    {
        Id = Guid.NewGuid();
        TableId = tableId;
        Status = TableSessionStatus.Active;
        OpenedAt = openedAt;
    }

    public Guid Id { get; private set; }

    public Guid TableId { get; private set; }

    public TableSessionStatus Status { get; private set; }

    public DateTimeOffset OpenedAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public Guid? ClosedByEmployeeId { get; private set; }

    public bool AcceptsNewOrders => Status == TableSessionStatus.Active;

    public static TableSession Open(Guid tableId, DateTimeOffset openedAt)
    {
        return new TableSession(tableId, openedAt);
    }

    public void Close(
        Guid employeeId,
        DateTimeOffset closedAt,
        IReadOnlyCollection<Order> orders)
    {
        ArgumentNullException.ThrowIfNull(orders);

        if (!TableSessionStateRules.CanClose(Status, hasPendingManagerIntervention: false))
        {
            throw new InvalidOperationException("Only an active table session can be closed.");
        }

        foreach (var order in orders)
        {
            if (order.TableSessionId != Id)
            {
                throw new InvalidOperationException(
                    $"Order '{order.Id}' does not belong to table session '{Id}'.");
            }
        }

        if (orders.Any(order => order.Status != OrderStatus.Delivered))
        {
            throw new InvalidOperationException(
                "The table session cannot be closed while an undelivered order remains.");
        }

        var hasPendingManagerIntervention = orders.Any(order =>
            OrderStateRules.CanResolveIntervention(
                order.Status,
                order.DeliveryOutcome,
                order.InterventionStatus));

        if (!TableSessionStateRules.CanClose(Status, hasPendingManagerIntervention))
        {
            throw new InvalidOperationException(
                "The table session cannot be closed while a manager intervention is pending.");
        }

        Status = TableSessionStatus.Closed;
        ClosedAt = closedAt;
        ClosedByEmployeeId = employeeId;
    }
}
