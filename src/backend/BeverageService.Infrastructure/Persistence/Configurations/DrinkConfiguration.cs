using BeverageService.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BeverageService.Infrastructure.Persistence.Configurations;

public sealed class DrinkConfiguration : IEntityTypeConfiguration<Drink>
{
    public void Configure(EntityTypeBuilder<Drink> builder)
    {
        builder.ToTable("Drinks");
        builder.HasKey(drink => drink.Id);
        builder.Property(drink => drink.Id).ValueGeneratedNever();
        builder.Property(drink => drink.Name).IsRequired();
        builder.Property(drink => drink.UnitPrice).HasColumnType("numeric(10,2)");
        builder.Property(drink => drink.IsAvailable).IsRequired();
    }
}
