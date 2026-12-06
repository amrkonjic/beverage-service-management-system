using BeverageService.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BeverageService.Infrastructure.Persistence.Configurations;

public sealed class TableAssignmentConfiguration : IEntityTypeConfiguration<TableAssignment>
{
    public void Configure(EntityTypeBuilder<TableAssignment> builder)
    {
        builder.ToTable("TableAssignments", table =>
            table.HasCheckConstraint(
                "CK_TableAssignments_EndAfterStart",
                "\"EndedAt\" IS NULL OR \"EndedAt\" >= \"AssignedAt\""));
        builder.HasKey(assignment => assignment.Id);
        builder.Property(assignment => assignment.Id).ValueGeneratedNever();
        builder.HasIndex(assignment => assignment.TableId)
            .IsUnique()
            .HasFilter("\"EndedAt\" IS NULL")
            .HasDatabaseName(DatabaseIndexNames.ActiveTableAssignmentTableId);
        builder.HasIndex(assignment => assignment.WaiterId);
        builder.HasOne<Table>()
            .WithMany()
            .HasForeignKey(assignment => assignment.TableId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
