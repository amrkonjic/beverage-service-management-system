using BeverageService.Domain;

namespace BeverageService.Api.Tests;

public class TableTests
{
    [Fact]
    public void CreateInitializesAnUnassignedTable()
    {
        const int number = 12;

        var table = Table.Create(number);

        Assert.NotEqual(Guid.Empty, table.Id);
        Assert.NotEqual(Guid.Empty, table.PublicCode);
        Assert.Equal(number, table.Number);
        Assert.Null(table.AssignedWaiterId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void CreateRequiresAPositiveTableNumber(int number)
    {
        Assert.Throws<ArgumentException>(() => Table.Create(number));
    }

    [Fact]
    public void AssignToAssignsTheFirstWaiter()
    {
        var table = Table.Create(1);
        var waiterId = Guid.NewGuid();

        table.AssignTo(waiterId);

        Assert.Equal(waiterId, table.AssignedWaiterId);
    }

    [Fact]
    public void AssignToCanReassignTheTableToAnotherWaiter()
    {
        var table = Table.Create(1);
        var firstWaiterId = Guid.NewGuid();
        var secondWaiterId = Guid.NewGuid();
        table.AssignTo(firstWaiterId);

        table.AssignTo(secondWaiterId);

        Assert.Equal(secondWaiterId, table.AssignedWaiterId);
    }

    [Fact]
    public void AssignToRejectsTheWaiterAlreadyAssignedToTheTable()
    {
        var table = Table.Create(1);
        var waiterId = Guid.NewGuid();
        table.AssignTo(waiterId);

        Assert.Throws<InvalidOperationException>(() => table.AssignTo(waiterId));
        Assert.Equal(waiterId, table.AssignedWaiterId);
    }

    [Fact]
    public void AssignToRejectsAnEmptyWaiterId()
    {
        var table = Table.Create(1);

        Assert.Throws<ArgumentException>(() => table.AssignTo(Guid.Empty));
        Assert.Null(table.AssignedWaiterId);
    }

    [Fact]
    public void IsAssignedToReturnsTrueForTheAssignedWaiter()
    {
        var table = Table.Create(1);
        var waiterId = Guid.NewGuid();
        table.AssignTo(waiterId);

        Assert.True(table.IsAssignedTo(waiterId));
    }

    [Fact]
    public void IsAssignedToReturnsFalseForAnotherWaiter()
    {
        var table = Table.Create(1);
        table.AssignTo(Guid.NewGuid());

        Assert.False(table.IsAssignedTo(Guid.NewGuid()));
    }

    [Fact]
    public void IsAssignedToReturnsFalseWhenTheTableIsUnassigned()
    {
        var table = Table.Create(1);

        Assert.False(table.IsAssignedTo(Guid.NewGuid()));
    }
}
