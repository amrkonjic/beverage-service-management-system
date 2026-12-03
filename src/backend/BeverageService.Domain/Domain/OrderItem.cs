namespace BeverageService.Domain;

public sealed class OrderItem
{
    private OrderItem()
    {
    }

    private OrderItem(Guid drinkId, string drinkName, decimal unitPrice, int quantity)
    {
        DrinkId = drinkId;
        DrinkName = drinkName;
        UnitPrice = unitPrice;
        Quantity = quantity;
    }

    public Guid DrinkId { get; private set; }

    public string DrinkName { get; private set; } = string.Empty;

    public decimal UnitPrice { get; private set; }

    public int Quantity { get; private set; }

    public static OrderItem Create(Guid drinkId, string drinkName, decimal unitPrice, int quantity)
    {
        if (drinkId == Guid.Empty)
        {
            throw new ArgumentException("A drink ID is required.", nameof(drinkId));
        }

        if (string.IsNullOrWhiteSpace(drinkName))
        {
            throw new ArgumentException("A drink name is required.", nameof(drinkName));
        }

        if (unitPrice <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(unitPrice),
                "An order item price must be greater than zero.");
        }

        if (quantity < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(quantity),
                "An order item quantity must be at least one.");
        }

        return new OrderItem(drinkId, drinkName.Trim(), unitPrice, quantity);
    }
}
