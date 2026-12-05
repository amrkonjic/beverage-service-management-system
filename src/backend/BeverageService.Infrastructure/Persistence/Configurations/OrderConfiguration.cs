using BeverageService.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BeverageService.Infrastructure.Persistence.Configurations;

public sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("Orders");
        builder.HasKey(order => order.Id);
        builder.Property(order => order.Id).ValueGeneratedNever();
        builder.Property(order => order.Status).HasConversion<string>();
        builder.Property(order => order.DeliveryOutcome).HasConversion<string>();
        builder.Property(order => order.InterventionStatus).HasConversion<string>();
        builder.Property(order => order.InterventionResolutionNote)
            .HasMaxLength(Order.MaximumInterventionResolutionNoteLength);
        builder.HasIndex(order => order.TableSessionId)
            .HasDatabaseName(DatabaseIndexNames.OrderTableSessionId);
        builder.HasIndex(order => order.IdempotencyKey)
            .IsUnique()
            .HasDatabaseName(DatabaseIndexNames.OrderIdempotencyKey);
        builder.OwnsMany(order => order.Items, items =>
        {
            items.ToTable("OrderItems");
            items.WithOwner().HasForeignKey("OrderId");
            items.Property<int>("Id");
            items.HasKey("OrderId", "Id");
            items.Property(item => item.DrinkId).IsRequired();
            items.Property(item => item.DrinkName).IsRequired();
            items.Property(item => item.UnitPrice).HasColumnType("numeric(10,2)");
            items.Property(item => item.Quantity).IsRequired();
        });
        builder.Navigation(order => order.Items)
            .UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasOne<TableSession>()
            .WithMany()
            .HasForeignKey(order => order.TableSessionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}
