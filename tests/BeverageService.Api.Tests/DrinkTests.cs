using BeverageService.Domain;

namespace BeverageService.Api.Tests;

public class DrinkTests
{
    [Fact]
    public void CreateInitializesAnAvailableDrink()
    {
        var drink = Drink.Create(" Iced tea ", 4.50m);

        Assert.NotEqual(Guid.Empty, drink.Id);
        Assert.Equal("Iced tea", drink.Name);
        Assert.Equal(4.50m, drink.UnitPrice);
        Assert.True(drink.IsAvailable);
    }

    [Fact]
    public void CreateCanInitializeAnUnavailableDrink()
    {
        var drink = Drink.Create("Iced tea", 4.50m, isAvailable: false);

        Assert.False(drink.IsAvailable);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void CreateRequiresAName(string name)
    {
        Assert.Throws<ArgumentException>(() => Drink.Create(name, 1m));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void CreateRequiresAPositivePrice(decimal unitPrice)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Drink.Create("Water", unitPrice));
    }

    [Fact]
    public void SetAvailabilityChangesDrinkAvailability()
    {
        var drink = Drink.Create("Water", 1m);

        drink.SetAvailability(false);

        Assert.False(drink.IsAvailable);
    }
}
