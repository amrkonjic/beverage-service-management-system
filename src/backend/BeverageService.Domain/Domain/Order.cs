namespace BeverageService.Domain;

public class Order
{
    public const int MaximumInterventionResolutionNoteLength = 500;

    private readonly List<OrderItem> _items = [];

    private Order(Guid tableSessionId, string idempotencyKey)
    {
        Id = Guid.NewGuid();
        TableSessionId = tableSessionId;
        Status = OrderStatus.New;
        InterventionStatus = InterventionStatus.NotRequired;
        IdempotencyKey = idempotencyKey;
        CreatedAt = DateTimeOffset.UtcNow;
    }

    public Guid Id { get; private set; }

    public Guid TableSessionId { get; private set; }

    public OrderStatus Status { get; private set; }

    public DeliveryOutcome? DeliveryOutcome { get; private set; }

    public InterventionStatus InterventionStatus { get; private set; }

    public string IdempotencyKey { get; private set; }

    public IReadOnlyCollection<OrderItem> Items => _items.AsReadOnly();

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? ClaimedByWaiterId { get; private set; }

    public DateTimeOffset? ClaimedAt { get; private set; }

    public DateTimeOffset? DeliveredAt { get; private set; }

    public Guid? InterventionResolvedByManagerId { get; private set; }

    public DateTimeOffset? InterventionResolvedAt { get; private set; }

    public string? InterventionResolutionNote { get; private set; }

    public static Order Create(
        Guid tableSessionId,
        string idempotencyKey,
        IReadOnlyCollection<OrderItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        if (items.Count == 0)
        {
            throw new ArgumentException("An order must contain at least one item.", nameof(items));
        }

        if (items.Any(item => item is null))
        {
            throw new ArgumentException("Order items cannot contain null values.", nameof(items));
        }

        var order = new Order(tableSessionId, idempotencyKey);
        order._items.AddRange(items);

        if (!OrderStateRules.IsValidState(
            order.Status,
            order.DeliveryOutcome,
            order.InterventionStatus))
        {
            throw new InvalidOperationException("The initial order state is invalid.");
        }

        return order;
    }

    public void Claim(Guid waiterId)
    {
        if (!OrderStateRules.CanClaim(Status))
        {
            throw new InvalidOperationException("Only a new order can be claimed.");
        }

        if (!OrderStateRules.IsValidState(
            OrderStatus.InProgress,
            DeliveryOutcome,
            InterventionStatus))
        {
            throw new InvalidOperationException("Claiming the order would create an invalid state.");
        }

        ClaimedByWaiterId = waiterId;
        ClaimedAt = DateTimeOffset.UtcNow;
        Status = OrderStatus.InProgress;
    }

    public void TransferTo(Guid waiterId)
    {
        if (waiterId == Guid.Empty)
        {
            throw new ArgumentException("A waiter ID is required.", nameof(waiterId));
        }

        if (ClaimedByWaiterId is null || !OrderStateRules.CanDeliver(Status))
        {
            throw new InvalidOperationException(
                "Only a claimed, undelivered order can be transferred.");
        }

        if (ClaimedByWaiterId == waiterId)
        {
            throw new InvalidOperationException(
                "The order is already assigned to this waiter.");
        }

        ClaimedByWaiterId = waiterId;
    }

    public void MarkDelivered(DeliveryOutcome outcome)
    {
        if (!OrderStateRules.CanDeliver(Status))
        {
            throw new InvalidOperationException("Only an in-progress order can be delivered.");
        }

        var nextInterventionStatus = outcome switch
        {
            Domain.DeliveryOutcome.WithoutIssue => Domain.InterventionStatus.NotRequired,
            Domain.DeliveryOutcome.WithIssue => Domain.InterventionStatus.Pending,
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "Unsupported delivery outcome.")
        };

        if (!OrderStateRules.IsValidState(
            OrderStatus.Delivered,
            outcome,
            nextInterventionStatus))
        {
            throw new InvalidOperationException("Delivering the order would create an invalid state.");
        }

        DeliveryOutcome = outcome;
        InterventionStatus = nextInterventionStatus;
        DeliveredAt = DateTimeOffset.UtcNow;
        Status = OrderStatus.Delivered;
    }

    public void ResolveIntervention(Guid managerId, string note)
    {
        if (string.IsNullOrWhiteSpace(note))
        {
            throw new ArgumentException("An intervention resolution note is required.", nameof(note));
        }

        var trimmedNote = note.Trim();
        if (trimmedNote.Length > MaximumInterventionResolutionNoteLength)
        {
            throw new ArgumentException(
                $"An intervention resolution note cannot exceed {MaximumInterventionResolutionNoteLength} characters.",
                nameof(note));
        }

        if (!OrderStateRules.CanResolveIntervention(Status, DeliveryOutcome, InterventionStatus))
        {
            throw new InvalidOperationException("Only a pending intervention can be resolved.");
        }

        if (!OrderStateRules.IsValidState(
            OrderStatus.Delivered,
            DeliveryOutcome,
            Domain.InterventionStatus.Resolved))
        {
            throw new InvalidOperationException("Resolving the intervention would create an invalid state.");
        }

        InterventionStatus = Domain.InterventionStatus.Resolved;
        InterventionResolvedByManagerId = managerId;
        InterventionResolvedAt = DateTimeOffset.UtcNow;
        InterventionResolutionNote = trimmedNote;
    }
}
