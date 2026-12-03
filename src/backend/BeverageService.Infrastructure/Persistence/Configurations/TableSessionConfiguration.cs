using BeverageService.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BeverageService.Infrastructure.Persistence.Configurations;

public sealed class TableSessionConfiguration : IEntityTypeConfiguration<TableSession>
{
    public void Configure(EntityTypeBuilder<TableSession> builder)
    {
        builder.ToTable("TableSessions");
        builder.HasKey(session => session.Id);
        builder.Property(session => session.Id).ValueGeneratedNever();
        builder.Property(session => session.Status).HasConversion<string>();
        builder.HasIndex(session => session.TableId)
            .IsUnique()
            .HasFilter("\"Status\" = 'Active'")
            .HasDatabaseName(DatabaseIndexNames.ActiveTableSessionTableId);
        builder.HasOne<Table>()
            .WithMany()
            .HasForeignKey(session => session.TableId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}
