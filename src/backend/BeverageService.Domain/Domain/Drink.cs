namespace BeverageService.Domain;

public sealed class Drink
{
    private Drink(string name, decimal unitPrice, bool isAvailable)
    {
        Id = Guid.NewGuid();
        Name = name;
        UnitPrice = unitPrice;
        IsAvailable = isAvailable;
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; }

    public decimal UnitPrice { get; private set; }

    public bool IsAvailable { get; private set; }

    public static Drink Create(string name, decimal unitPrice, bool isAvailable = true)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A drink name is required.", nameof(name));
        }

        if (unitPrice <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(unitPrice),
                "A drink price must be greater than zero.");
        }

        return new Drink(name.Trim(), unitPrice, isAvailable);
    }

    public void SetAvailability(bool isAvailable)
    {
        IsAvailable = isAvailable;
    }
}
