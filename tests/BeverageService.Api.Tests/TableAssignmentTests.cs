using BeverageService.Domain;

namespace BeverageService.Api.Tests;

public sealed class TableAssignmentTests
{
    [Fact]
    public void StartCreatesAnActiveAssignment()
    {
        var tableId = Guid.NewGuid();
        var waiterId = Guid.NewGuid();
        var assignedAt = new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);

        var assignment = TableAssignment.Start(tableId, waiterId, assignedAt);

        Assert.NotEqual(Guid.Empty, assignment.Id);
        Assert.Equal(tableId, assignment.TableId);
        Assert.Equal(waiterId, assignment.WaiterId);
        Assert.Equal(assignedAt, assignment.AssignedAt);
        Assert.Null(assignment.EndedAt);
    }

    [Fact]
    public void EndRecordsTheTimeAndCannotBeRepeated()
    {
        var assignedAt = new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);
        var endedAt = assignedAt.AddHours(1);
        var assignment = TableAssignment.Start(Guid.NewGuid(), Guid.NewGuid(), assignedAt);

        assignment.End(endedAt);

        Assert.Equal(endedAt, assignment.EndedAt);
        Assert.Throws<InvalidOperationException>(() => assignment.End(endedAt));
    }

    [Fact]
    public void EndCannotPrecedeStart()
    {
        var assignedAt = new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);
        var assignment = TableAssignment.Start(Guid.NewGuid(), Guid.NewGuid(), assignedAt);

        Assert.Throws<ArgumentOutOfRangeException>(() => assignment.End(assignedAt.AddTicks(-1)));
        Assert.Null(assignment.EndedAt);
    }
}
