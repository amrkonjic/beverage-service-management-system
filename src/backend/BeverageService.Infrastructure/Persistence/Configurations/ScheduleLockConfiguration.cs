using BeverageService.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BeverageService.Infrastructure.Persistence.Configurations;

public sealed class ScheduleLockConfiguration : IEntityTypeConfiguration<ScheduleLock>
{
    public void Configure(EntityTypeBuilder<ScheduleLock> builder)
    {
        builder.ToTable("ScheduleLocks");
        builder.HasKey(scheduleLock => scheduleLock.Id);
        builder.Property(scheduleLock => scheduleLock.Id).ValueGeneratedNever();
    }
}
