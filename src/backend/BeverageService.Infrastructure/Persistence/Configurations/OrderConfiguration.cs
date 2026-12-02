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
        builder.HasIndex(order => order.IdempotencyKey)
            .IsUnique()
            .HasDatabaseName("UX_Orders_IdempotencyKey");
        builder.HasOne<TableSession>()
            .WithMany()
            .HasForeignKey(order => order.TableSessionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}
