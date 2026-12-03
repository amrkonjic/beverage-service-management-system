using BeverageService.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BeverageService.Infrastructure.Persistence.Configurations;

public sealed class TableConfiguration : IEntityTypeConfiguration<Table>
{
    public void Configure(EntityTypeBuilder<Table> builder)
    {
        builder.ToTable("Tables");
        builder.HasKey(table => table.Id);
        builder.Property(table => table.Id).ValueGeneratedNever();
        builder.HasIndex(table => table.Number)
            .IsUnique()
            .HasDatabaseName(DatabaseIndexNames.TableNumber);
        builder.HasIndex(table => table.PublicCode)
            .IsUnique()
            .HasDatabaseName(DatabaseIndexNames.TablePublicCode);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}
