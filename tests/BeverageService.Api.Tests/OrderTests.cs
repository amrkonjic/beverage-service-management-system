using BeverageService.Domain;

namespace BeverageService.Api.Tests;

public class OrderTests
{
    [Fact]
    public void CreateInitializesANewOrder()
    {
        var tableSessionId = Guid.NewGuid();
        const string idempotencyKey = "request-key";
        var item = CreateOrderItem();

        var order = Order.Create(tableSessionId, idempotencyKey, [item]);

        Assert.NotEqual(Guid.Empty, order.Id);
        Assert.Equal(tableSessionId, order.TableSessionId);
        Assert.Equal(OrderStatus.New, order.Status);
        Assert.Null(order.DeliveryOutcome);
        Assert.Equal(InterventionStatus.NotRequired, order.InterventionStatus);
        Assert.Equal(idempotencyKey, order.IdempotencyKey);
        Assert.Same(item, Assert.Single(order.Items));
        Assert.NotEqual(default, order.CreatedAt);
        Assert.Null(order.ClaimedByWaiterId);
        Assert.Null(order.ClaimedAt);
        Assert.Null(order.DeliveredAt);
    }

    [Fact]
    public void OrderCanBeClaimedAndDeliveredWithoutIssue()
    {
        var order = CreateOrder();
        var waiterId = Guid.NewGuid();

        order.Claim(waiterId);
        order.MarkDelivered(DeliveryOutcome.WithoutIssue);

        Assert.Equal(OrderStatus.Delivered, order.Status);
        Assert.Equal(DeliveryOutcome.WithoutIssue, order.DeliveryOutcome);
        Assert.Equal(InterventionStatus.NotRequired, order.InterventionStatus);
        Assert.Equal(waiterId, order.ClaimedByWaiterId);
        Assert.NotNull(order.ClaimedAt);
        Assert.NotNull(order.DeliveredAt);
        Assert.Null(order.InterventionResolvedByManagerId);
        Assert.Null(order.InterventionResolutionNote);
    }

    [Fact]
    public void CreateRequiresAtLeastOneOrderItem()
    {
        Assert.Throws<ArgumentException>(
            () => Order.Create(Guid.NewGuid(), "request-key", []));
    }

    [Fact]
    public void ItemsCannotBeChangedThroughTheReturnedCollection()
    {
        var order = CreateOrder();
        var items = Assert.IsAssignableFrom<IList<OrderItem>>(order.Items);

        Assert.Throws<NotSupportedException>(() => items.Clear());
    }

    [Fact]
    public void OrderCanBeDeliveredWithIssueAndInterventionResolvedWithNote()
    {
        var order = CreateOrder();
        var waiterId = Guid.NewGuid();
        var managerId = Guid.NewGuid();

        order.Claim(waiterId);
        order.MarkDelivered(DeliveryOutcome.WithIssue);

        Assert.Equal(OrderStatus.Delivered, order.Status);
        Assert.Equal(DeliveryOutcome.WithIssue, order.DeliveryOutcome);
        Assert.Equal(InterventionStatus.Pending, order.InterventionStatus);
        Assert.NotNull(order.DeliveredAt);

        order.ResolveIntervention(managerId, "Guest reported an issue.");

        Assert.Equal(InterventionStatus.Resolved, order.InterventionStatus);
        Assert.Equal(managerId, order.InterventionResolvedByManagerId);
        Assert.NotNull(order.InterventionResolvedAt);
        Assert.Equal("Guest reported an issue.", order.InterventionResolutionNote);
    }

    [Fact]
    public void ResolvingInterventionTrimsTheNote()
    {
        var order = CreateClaimedOrder();
        order.MarkDelivered(DeliveryOutcome.WithIssue);

        order.ResolveIntervention(Guid.NewGuid(), "  Resolved by manager.  ");

        Assert.Equal("Resolved by manager.", order.InterventionResolutionNote);
    }

    [Fact]
    public void ResolvingInterventionRejectsANoteLongerThanTheMaximum()
    {
        var order = CreateClaimedOrder();
        order.MarkDelivered(DeliveryOutcome.WithIssue);
        var note = new string('x', Order.MaximumInterventionResolutionNoteLength + 1);

        var exception = Assert.Throws<ArgumentException>(
            () => order.ResolveIntervention(Guid.NewGuid(), note));

        Assert.Contains(
            Order.MaximumInterventionResolutionNoteLength.ToString(),
            exception.Message);
        Assert.Equal(InterventionStatus.Pending, order.InterventionStatus);
        Assert.Null(order.InterventionResolvedAt);
    }

    [Fact]
    public void ResolvingInterventionAcceptsANoteAtTheMaximumLength()
    {
        var order = CreateClaimedOrder();
        order.MarkDelivered(DeliveryOutcome.WithIssue);
        var note = new string('x', Order.MaximumInterventionResolutionNoteLength);

        order.ResolveIntervention(Guid.NewGuid(), note);

        Assert.Equal(note, order.InterventionResolutionNote);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ResolvingInterventionRequiresANonEmptyNote(string note)
    {
        var order = CreateOrder();
        order.Claim(Guid.NewGuid());
        order.MarkDelivered(DeliveryOutcome.WithIssue);

        Assert.Throws<ArgumentException>(() => order.ResolveIntervention(Guid.NewGuid(), note));
        Assert.Equal(InterventionStatus.Pending, order.InterventionStatus);
        Assert.Null(order.InterventionResolvedAt);
    }

    [Fact]
    public void CannotClaimAnOrderTwice()
    {
        var order = CreateOrder();
        order.Claim(Guid.NewGuid());
        var claimedBy = order.ClaimedByWaiterId;

        Assert.Throws<InvalidOperationException>(() => order.Claim(Guid.NewGuid()));
        Assert.Equal(claimedBy, order.ClaimedByWaiterId);
    }

    [Fact]
    public void InProgressOrderCanBeTransferredToAnotherWaiter()
    {
        var order = CreateClaimedOrder();
        var previousWaiterId = order.ClaimedByWaiterId;
        var claimedAt = order.ClaimedAt;
        var nextWaiterId = Guid.NewGuid();

        order.TransferTo(nextWaiterId);

        Assert.Equal(nextWaiterId, order.ClaimedByWaiterId);
        Assert.NotEqual(previousWaiterId, order.ClaimedByWaiterId);
        Assert.Equal(claimedAt, order.ClaimedAt);
        Assert.Equal(OrderStatus.InProgress, order.Status);
    }

    [Fact]
    public void NewOrderCannotBeTransferredBeforeItIsClaimed()
    {
        var order = CreateOrder();

        Assert.Throws<InvalidOperationException>(() => order.TransferTo(Guid.NewGuid()));
        Assert.Null(order.ClaimedByWaiterId);
        Assert.Null(order.ClaimedAt);
    }

    [Fact]
    public void DeliveredOrderCannotBeTransferred()
    {
        var order = CreateClaimedOrder();
        order.MarkDelivered(DeliveryOutcome.WithoutIssue);
        var claimedBy = order.ClaimedByWaiterId;

        Assert.Throws<InvalidOperationException>(() => order.TransferTo(Guid.NewGuid()));
        Assert.Equal(claimedBy, order.ClaimedByWaiterId);
    }

    [Fact]
    public void TransferRejectsAnEmptyWaiterId()
    {
        var order = CreateClaimedOrder();
        var claimedBy = order.ClaimedByWaiterId;
        var claimedAt = order.ClaimedAt;

        Assert.Throws<ArgumentException>(() => order.TransferTo(Guid.Empty));
        Assert.Equal(claimedBy, order.ClaimedByWaiterId);
        Assert.Equal(claimedAt, order.ClaimedAt);
    }

    [Fact]
    public void TransferRejectsTheWaiterAlreadyResponsibleForTheOrder()
    {
        var order = CreateClaimedOrder();
        var claimedBy = order.ClaimedByWaiterId;
        var claimedAt = order.ClaimedAt;

        Assert.Throws<InvalidOperationException>(() => order.TransferTo(claimedBy!.Value));
        Assert.Equal(claimedBy, order.ClaimedByWaiterId);
        Assert.Equal(claimedAt, order.ClaimedAt);
    }

    [Fact]
    public void CannotClaimADeliveredOrder()
    {
        var order = CreateClaimedOrder();
        order.MarkDelivered(DeliveryOutcome.WithoutIssue);

        Assert.Throws<InvalidOperationException>(() => order.Claim(Guid.NewGuid()));
    }

    [Fact]
    public void CannotDeliverAnOrderThatHasNotBeenClaimed()
    {
        var order = CreateOrder();

        Assert.Throws<InvalidOperationException>(
            () => order.MarkDelivered(DeliveryOutcome.WithoutIssue));
        Assert.Equal(OrderStatus.New, order.Status);
        Assert.Null(order.DeliveryOutcome);
    }

    [Fact]
    public void CannotDeliverAnOrderTwice()
    {
        var order = CreateClaimedOrder();
        order.MarkDelivered(DeliveryOutcome.WithoutIssue);

        Assert.Throws<InvalidOperationException>(
            () => order.MarkDelivered(DeliveryOutcome.WithoutIssue));
    }

    [Fact]
    public void CannotResolveInterventionWhenNoneWasRequested()
    {
        var order = CreateClaimedOrder();
        order.MarkDelivered(DeliveryOutcome.WithoutIssue);

        Assert.Throws<InvalidOperationException>(
            () => order.ResolveIntervention(Guid.NewGuid(), "No intervention exists."));
        Assert.Equal(InterventionStatus.NotRequired, order.InterventionStatus);
    }

    [Fact]
    public void CannotResolveInterventionBeforeDelivery()
    {
        var order = CreateOrder();

        Assert.Throws<InvalidOperationException>(
            () => order.ResolveIntervention(Guid.NewGuid(), "Not delivered."));
    }

    [Fact]
    public void CannotResolveInterventionMoreThanOnce()
    {
        var order = CreateClaimedOrder();
        order.MarkDelivered(DeliveryOutcome.WithIssue);
        order.ResolveIntervention(Guid.NewGuid(), "First resolution.");
        var resolvedBy = order.InterventionResolvedByManagerId;

        Assert.Throws<InvalidOperationException>(
            () => order.ResolveIntervention(Guid.NewGuid(), "Second resolution."));
        Assert.Equal(resolvedBy, order.InterventionResolvedByManagerId);
    }

    [Fact]
    public void RejectsAnUnsupportedDeliveryOutcome()
    {
        var order = CreateClaimedOrder();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => order.MarkDelivered((DeliveryOutcome)int.MaxValue));
        Assert.Equal(OrderStatus.InProgress, order.Status);
        Assert.Null(order.DeliveryOutcome);
    }

    private static Order CreateOrder()
    {
        return Order.Create(Guid.NewGuid(), "request-key", [CreateOrderItem()]);
    }

    private static OrderItem CreateOrderItem()
    {
        return OrderItem.Create(Guid.NewGuid(), "Water", 2m, 1);
    }

    private static Order CreateClaimedOrder()
    {
        var order = CreateOrder();
        order.Claim(Guid.NewGuid());
        return order;
    }
}
