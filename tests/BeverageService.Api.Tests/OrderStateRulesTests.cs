using BeverageService.Api.Domain;

namespace BeverageService.Api.Tests;

public class OrderStateRulesTests
{
    [Fact]
    public void NewOrderCanBeClaimed()
    {
        Assert.True(OrderStateRules.CanClaim(OrderStatus.New));
    }

    [Fact]
    public void AlreadyClaimedOrderCannotBeClaimedAgain()
    {
        Assert.False(OrderStateRules.CanClaim(OrderStatus.InProgress));
        Assert.False(OrderStateRules.CanClaim(OrderStatus.Delivered));
    }

    [Fact]
    public void InProgressOrderCanBeDelivered()
    {
        Assert.True(OrderStateRules.CanDeliver(OrderStatus.InProgress));
    }

    [Fact]
    public void NewAndInProgressOrdersCannotHaveDeliveryOutcome()
    {
        Assert.False(OrderStateRules.IsValidState(
            OrderStatus.New,
            DeliveryOutcome.WithoutIssue,
            InterventionStatus.NotRequired));

        Assert.False(OrderStateRules.IsValidState(
            OrderStatus.InProgress,
            DeliveryOutcome.WithIssue,
            InterventionStatus.Pending));
    }

    [Fact]
    public void DeliveredWithoutIssueIsValidWithoutIntervention()
    {
        Assert.True(OrderStateRules.IsValidState(
            OrderStatus.Delivered,
            DeliveryOutcome.WithoutIssue,
            InterventionStatus.NotRequired));
    }

    [Fact]
    public void DeliveredWithIssueCanBePendingOrResolved()
    {
        Assert.True(OrderStateRules.IsValidState(
            OrderStatus.Delivered,
            DeliveryOutcome.WithIssue,
            InterventionStatus.Pending));

        Assert.True(OrderStateRules.IsValidState(
            OrderStatus.Delivered,
            DeliveryOutcome.WithIssue,
            InterventionStatus.Resolved));
    }

    [Theory]
    [InlineData(DeliveryOutcome.WithoutIssue, InterventionStatus.Pending)]
    [InlineData(DeliveryOutcome.WithoutIssue, InterventionStatus.Resolved)]
    [InlineData(DeliveryOutcome.WithIssue, InterventionStatus.NotRequired)]
    public void InvalidDeliveredCombinationsAreRejected(
        DeliveryOutcome deliveryOutcome,
        InterventionStatus interventionStatus)
    {
        Assert.False(OrderStateRules.IsValidState(
            OrderStatus.Delivered,
            deliveryOutcome,
            interventionStatus));
    }

    [Theory]
    [InlineData(OrderStatus.New, null, InterventionStatus.NotRequired)]
    [InlineData(OrderStatus.InProgress, null, InterventionStatus.NotRequired)]
    [InlineData(OrderStatus.Delivered, DeliveryOutcome.WithoutIssue, InterventionStatus.NotRequired)]
    [InlineData(OrderStatus.Delivered, DeliveryOutcome.WithIssue, InterventionStatus.Pending)]
    [InlineData(OrderStatus.Delivered, DeliveryOutcome.WithIssue, InterventionStatus.Resolved)]
    public void EveryAllowedStateCombinationIsAccepted(
        OrderStatus status,
        DeliveryOutcome? deliveryOutcome,
        InterventionStatus interventionStatus)
    {
        Assert.True(OrderStateRules.IsValidState(status, deliveryOutcome, interventionStatus));
    }

    [Theory]
    [InlineData(OrderStatus.New, null, InterventionStatus.Pending)]
    [InlineData(OrderStatus.New, null, InterventionStatus.Resolved)]
    [InlineData(OrderStatus.New, DeliveryOutcome.WithoutIssue, InterventionStatus.NotRequired)]
    [InlineData(OrderStatus.New, DeliveryOutcome.WithoutIssue, InterventionStatus.Pending)]
    [InlineData(OrderStatus.New, DeliveryOutcome.WithoutIssue, InterventionStatus.Resolved)]
    [InlineData(OrderStatus.New, DeliveryOutcome.WithIssue, InterventionStatus.NotRequired)]
    [InlineData(OrderStatus.New, DeliveryOutcome.WithIssue, InterventionStatus.Pending)]
    [InlineData(OrderStatus.New, DeliveryOutcome.WithIssue, InterventionStatus.Resolved)]
    [InlineData(OrderStatus.InProgress, null, InterventionStatus.Pending)]
    [InlineData(OrderStatus.InProgress, null, InterventionStatus.Resolved)]
    [InlineData(OrderStatus.InProgress, DeliveryOutcome.WithoutIssue, InterventionStatus.NotRequired)]
    [InlineData(OrderStatus.InProgress, DeliveryOutcome.WithoutIssue, InterventionStatus.Pending)]
    [InlineData(OrderStatus.InProgress, DeliveryOutcome.WithoutIssue, InterventionStatus.Resolved)]
    [InlineData(OrderStatus.InProgress, DeliveryOutcome.WithIssue, InterventionStatus.NotRequired)]
    [InlineData(OrderStatus.InProgress, DeliveryOutcome.WithIssue, InterventionStatus.Pending)]
    [InlineData(OrderStatus.InProgress, DeliveryOutcome.WithIssue, InterventionStatus.Resolved)]
    [InlineData(OrderStatus.Delivered, null, InterventionStatus.NotRequired)]
    [InlineData(OrderStatus.Delivered, null, InterventionStatus.Pending)]
    [InlineData(OrderStatus.Delivered, null, InterventionStatus.Resolved)]
    [InlineData(OrderStatus.Delivered, DeliveryOutcome.WithoutIssue, InterventionStatus.Pending)]
    [InlineData(OrderStatus.Delivered, DeliveryOutcome.WithoutIssue, InterventionStatus.Resolved)]
    [InlineData(OrderStatus.Delivered, DeliveryOutcome.WithIssue, InterventionStatus.NotRequired)]
    public void EveryDisallowedStateCombinationIsRejected(
        OrderStatus status,
        DeliveryOutcome? deliveryOutcome,
        InterventionStatus interventionStatus)
    {
        Assert.False(OrderStateRules.IsValidState(status, deliveryOutcome, interventionStatus));
    }

    [Fact]
    public void PendingWithIssueInterventionCanBeResolved()
    {
        Assert.True(OrderStateRules.CanResolveIntervention(
            OrderStatus.Delivered,
            DeliveryOutcome.WithIssue,
            InterventionStatus.Pending));
    }

    [Fact]
    public void InterventionsCannotBeResolvedForWithoutIssueOrders()
    {
        Assert.False(OrderStateRules.CanResolveIntervention(
            OrderStatus.Delivered,
            DeliveryOutcome.WithoutIssue,
            InterventionStatus.Pending));
    }
}
