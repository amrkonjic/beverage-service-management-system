namespace BeverageService.Api.Domain;

public static class OrderStateRules
{
    public static bool CanClaim(OrderStatus status)
    {
        return status == OrderStatus.New;
    }

    public static bool CanDeliver(OrderStatus status)
    {
        return status == OrderStatus.InProgress;
    }

    public static bool CanResolveIntervention(
        OrderStatus status,
        DeliveryOutcome? deliveryOutcome,
        InterventionStatus interventionStatus)
    {
        return status == OrderStatus.Delivered
            && deliveryOutcome == DeliveryOutcome.WithIssue
            && interventionStatus == InterventionStatus.Pending;
    }

    public static bool IsValidState(
        OrderStatus status,
        DeliveryOutcome? deliveryOutcome,
        InterventionStatus interventionStatus)
    {
        if (status is OrderStatus.New or OrderStatus.InProgress)
        {
            return deliveryOutcome is null
                && interventionStatus == InterventionStatus.NotRequired;
        }

        if (status == OrderStatus.Delivered
            && deliveryOutcome == DeliveryOutcome.WithoutIssue)
        {
            return interventionStatus == InterventionStatus.NotRequired;
        }

        return status == OrderStatus.Delivered
            && deliveryOutcome == DeliveryOutcome.WithIssue
            && interventionStatus is InterventionStatus.Pending or InterventionStatus.Resolved;
    }
}
