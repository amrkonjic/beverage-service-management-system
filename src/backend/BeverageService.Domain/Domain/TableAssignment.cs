namespace BeverageService.Domain;

public sealed class TableAssignment
{
    private TableAssignment()
    {
    }

    private TableAssignment(Guid tableId, Guid waiterId, DateTimeOffset assignedAt)
    {
        Id = Guid.NewGuid();
        TableId = tableId;
        WaiterId = waiterId;
        AssignedAt = assignedAt;
    }

    public Guid Id { get; private set; }

    public Guid TableId { get; private set; }

    public Guid WaiterId { get; private set; }

    public DateTimeOffset AssignedAt { get; private set; }

    public DateTimeOffset? EndedAt { get; private set; }

    public static TableAssignment Start(
        Guid tableId,
        Guid waiterId,
        DateTimeOffset assignedAt)
    {
        if (tableId == Guid.Empty)
        {
            throw new ArgumentException("A table ID is required.", nameof(tableId));
        }

        if (waiterId == Guid.Empty)
        {
            throw new ArgumentException("A waiter ID is required.", nameof(waiterId));
        }

        return new TableAssignment(tableId, waiterId, assignedAt);
    }

    public void End(DateTimeOffset endedAt)
    {
        if (EndedAt is not null)
        {
            throw new InvalidOperationException("The table assignment has already ended.");
        }

        if (endedAt < AssignedAt)
        {
            throw new ArgumentOutOfRangeException(
                nameof(endedAt),
                "An assignment cannot end before it starts.");
        }

        EndedAt = endedAt;
    }
}
