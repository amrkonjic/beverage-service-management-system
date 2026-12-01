namespace BeverageService.Api.Domain;

public sealed class ScheduleLock
{
    private ScheduleLock(Guid lockedByManagerId, DateTimeOffset lockedAt)
    {
        Id = Guid.NewGuid();
        LockedAt = lockedAt;
        LockedByManagerId = lockedByManagerId;
    }

    public Guid Id { get; private set; }

    public DateTimeOffset LockedAt { get; private set; }

    public Guid LockedByManagerId { get; private set; }

    public static ScheduleLock Lock(
        Guid managerId,
        DateTimeOffset lockedAt,
        IReadOnlyCollection<Table> tables)
    {
        ArgumentNullException.ThrowIfNull(tables);

        if (managerId == Guid.Empty)
        {
            throw new ArgumentException("A manager ID is required.", nameof(managerId));
        }

        var unassignedTableNumbers = tables
            .Where(table => table.AssignedWaiterId is null)
            .Select(table => table.Number)
            .ToArray();

        if (unassignedTableNumbers.Length > 0)
        {
            throw UnassignedTablesException.Create(unassignedTableNumbers);
        }

        return new ScheduleLock(managerId, lockedAt);
    }
}
