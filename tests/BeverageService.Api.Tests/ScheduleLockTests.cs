using BeverageService.Api.Domain;

namespace BeverageService.Api.Tests;

public class ScheduleLockTests
{
    [Fact]
    public void LockCreatesALockWhenAllTablesAreAssigned()
    {
        var managerId = Guid.NewGuid();
        var lockedAt = new DateTimeOffset(2026, 11, 27, 8, 30, 0, TimeSpan.Zero);
        var tables = new[]
        {
            CreateAssignedTable(1),
            CreateAssignedTable(2)
        };

        var scheduleLock = ScheduleLock.Lock(managerId, lockedAt, tables);

        Assert.NotEqual(Guid.Empty, scheduleLock.Id);
        Assert.Equal(managerId, scheduleLock.LockedByManagerId);
        Assert.Equal(lockedAt, scheduleLock.LockedAt);
    }

    [Fact]
    public void LockRejectsUnassignedTablesAndIncludesTheirNumbers()
    {
        var tables = new[]
        {
            CreateAssignedTable(1),
            Table.Create(4),
            Table.Create(7)
        };

        var exception = Assert.Throws<UnassignedTablesException>(
            () => ScheduleLock.Lock(
                Guid.NewGuid(),
                new DateTimeOffset(2026, 11, 27, 8, 30, 0, TimeSpan.Zero),
                tables));

        Assert.Equal(new[] { 4, 7 }, exception.UnassignedTableNumbers);
        Assert.Throws<NotSupportedException>(
            () => ((IList<int>)exception.UnassignedTableNumbers)[0] = 9);
    }

    [Fact]
    public void LockDoesNotPreventReassignmentAfterward()
    {
        var table = CreateAssignedTable(1);
        var tables = new[] { table };
        ScheduleLock.Lock(
            Guid.NewGuid(),
            new DateTimeOffset(2026, 11, 27, 8, 30, 0, TimeSpan.Zero),
            tables);
        var nextWaiterId = Guid.NewGuid();

        table.AssignTo(nextWaiterId);

        Assert.Equal(nextWaiterId, table.AssignedWaiterId);
    }

    [Fact]
    public void LockRejectsAnEmptyManagerId()
    {
        var tables = new[] { CreateAssignedTable(1) };

        Assert.Throws<ArgumentException>(
            () => ScheduleLock.Lock(Guid.Empty, DateTimeOffset.UtcNow, tables));
    }

    private static Table CreateAssignedTable(int number)
    {
        var table = Table.Create(number);
        table.AssignTo(Guid.NewGuid());
        return table;
    }
}
