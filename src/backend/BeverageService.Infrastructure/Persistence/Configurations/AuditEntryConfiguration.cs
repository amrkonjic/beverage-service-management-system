using BeverageService.Infrastructure.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BeverageService.Infrastructure.Persistence.Configurations;

public sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("AuditEntries");
        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Id).ValueGeneratedNever();
        builder.Property(entry => entry.EntityType).HasMaxLength(100).IsRequired();
        builder.Property(entry => entry.Action).HasMaxLength(50).IsRequired();
        builder.Property(entry => entry.Details).HasMaxLength(500);
        builder.HasIndex(entry => new { entry.EntityType, entry.EntityId })
            .HasDatabaseName(DatabaseIndexNames.AuditEntryEntity);
        builder.HasIndex(entry => entry.OccurredAt)
            .HasDatabaseName(DatabaseIndexNames.AuditEntryOccurredAt);
    }
}
