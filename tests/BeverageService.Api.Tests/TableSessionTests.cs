using BeverageService.Domain;

namespace BeverageService.Api.Tests;

public class TableSessionTests
{
    [Fact]
    public void OpenCreatesAnActiveSessionThatAcceptsNewOrders()
    {
        var tableId = Guid.NewGuid();
        var openedAt = DateTimeOffset.UtcNow;

        var session = TableSession.Open(tableId, openedAt);

        Assert.NotEqual(Guid.Empty, session.Id);
        Assert.Equal(tableId, session.TableId);
        Assert.Equal(TableSessionStatus.Active, session.Status);
        Assert.Equal(openedAt, session.OpenedAt);
        Assert.Null(session.ClosedAt);
        Assert.Null(session.ClosedByEmployeeId);
        Assert.True(session.AcceptsNewOrders);
    }

    [Fact]
    public void ActiveSessionCanBeClosedWithoutPendingIntervention()
    {
        var session = CreateSession();
        var employeeId = Guid.NewGuid();
        var closedAt = DateTimeOffset.UtcNow;

        session.Close(employeeId, closedAt, Array.Empty<Order>());

        Assert.Equal(TableSessionStatus.Closed, session.Status);
        Assert.Equal(closedAt, session.ClosedAt);
        Assert.Equal(employeeId, session.ClosedByEmployeeId);
    }

    [Fact]
    public void SessionCannotBeClosedWhileAnInterventionIsPending()
    {
        var session = CreateSession();
        var order = CreateDeliveredOrderWithIssue(session.Id);

        var exception = Assert.Throws<InvalidOperationException>(
            () => session.Close(Guid.NewGuid(), DateTimeOffset.UtcNow, [order]));

        Assert.Contains("manager intervention is pending", exception.Message);
        Assert.Equal(TableSessionStatus.Active, session.Status);
        Assert.Null(session.ClosedAt);
    }

    [Fact]
    public void SessionCanBeClosedAfterInterventionIsResolved()
    {
        var session = CreateSession();
        var order = CreateDeliveredOrderWithIssue(session.Id);
        order.ResolveIntervention(Guid.NewGuid(), "Resolved by the manager.");
        var closedAt = DateTimeOffset.UtcNow;

        session.Close(Guid.NewGuid(), closedAt, [order]);

        Assert.Equal(TableSessionStatus.Closed, session.Status);
        Assert.Equal(closedAt, session.ClosedAt);
    }

    [Fact]
    public void SessionCannotBeClosedWithAnOrderFromAnotherSession()
    {
        var session = CreateSession();
        var order = Order.Create(Guid.NewGuid(), "request-key", [CreateOrderItem()]);

        var exception = Assert.Throws<InvalidOperationException>(
            () => session.Close(Guid.NewGuid(), DateTimeOffset.UtcNow, [order]));

        Assert.Contains("does not belong to table session", exception.Message);
        Assert.Equal(TableSessionStatus.Active, session.Status);
    }

    [Theory]
    [InlineData(OrderStatus.New)]
    [InlineData(OrderStatus.InProgress)]
    public void SessionCannotBeClosedWhileAnOrderIsUndelivered(OrderStatus status)
    {
        var session = CreateSession();
        var order = Order.Create(session.Id, "request-key", [CreateOrderItem()]);
        if (status == OrderStatus.InProgress)
        {
            order.Claim(Guid.NewGuid());
        }

        var exception = Assert.Throws<InvalidOperationException>(
            () => session.Close(Guid.NewGuid(), DateTimeOffset.UtcNow, [order]));

        Assert.Contains("undelivered order", exception.Message);
        Assert.Equal(TableSessionStatus.Active, session.Status);
        Assert.Null(session.ClosedAt);
        Assert.Null(session.ClosedByEmployeeId);
    }

    [Fact]
    public void ClosedSessionCannotBeClosedAgain()
    {
        var session = CreateSession();
        session.Close(Guid.NewGuid(), DateTimeOffset.UtcNow, Array.Empty<Order>());

        var exception = Assert.Throws<InvalidOperationException>(
            () => session.Close(Guid.NewGuid(), DateTimeOffset.UtcNow, Array.Empty<Order>()));

        Assert.Contains("Only an active table session", exception.Message);
    }

    [Fact]
    public void ClosedSessionDoesNotAcceptNewOrders()
    {
        var session = CreateSession();
        session.Close(Guid.NewGuid(), DateTimeOffset.UtcNow, Array.Empty<Order>());

        Assert.False(session.AcceptsNewOrders);
    }

    private static TableSession CreateSession()
    {
        return TableSession.Open(Guid.NewGuid(), DateTimeOffset.UtcNow);
    }

    private static Order CreateDeliveredOrderWithIssue(Guid tableSessionId)
    {
        var order = Order.Create(tableSessionId, "request-key", [CreateOrderItem()]);
        order.Claim(Guid.NewGuid());
        order.MarkDelivered(DeliveryOutcome.WithIssue);
        return order;
    }

    private static OrderItem CreateOrderItem()
    {
        return OrderItem.Create(Guid.NewGuid(), "Water", 2m, 1);
    }
}
