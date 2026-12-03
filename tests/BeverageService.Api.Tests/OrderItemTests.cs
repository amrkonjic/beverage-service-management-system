using BeverageService.Domain;

namespace BeverageService.Api.Tests;

public class OrderItemTests
{
    [Fact]
    public void CreateStoresDrinkSnapshotAndQuantity()
    {
        var drinkId = Guid.NewGuid();

        var item = OrderItem.Create(drinkId, " Sparkling water ", 3m, 2);

        Assert.Equal(drinkId, item.DrinkId);
        Assert.Equal("Sparkling water", item.DrinkName);
        Assert.Equal(3m, item.UnitPrice);
        Assert.Equal(2, item.Quantity);
    }

    [Fact]
    public void CreateRejectsAnEmptyDrinkId()
    {
        Assert.Throws<ArgumentException>(() => OrderItem.Create(Guid.Empty, "Water", 1m, 1));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void CreateRequiresADrinkName(string name)
    {
        Assert.Throws<ArgumentException>(() => OrderItem.Create(Guid.NewGuid(), name, 1m, 1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void CreateRequiresAPositivePrice(decimal unitPrice)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => OrderItem.Create(Guid.NewGuid(), "Water", unitPrice, 1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void CreateRequiresAQuantityOfAtLeastOne(int quantity)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => OrderItem.Create(Guid.NewGuid(), "Water", 1m, quantity));
    }
}
