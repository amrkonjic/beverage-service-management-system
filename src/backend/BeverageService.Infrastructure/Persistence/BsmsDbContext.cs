using BeverageService.Domain;
using BeverageService.Infrastructure.Auditing;
using BeverageService.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BeverageService.Infrastructure.Persistence;

public sealed class BsmsDbContext : IdentityDbContext<Employee, IdentityRole<Guid>, Guid>
{
    public BsmsDbContext(DbContextOptions<BsmsDbContext> options)
        : base(options)
    {
    }

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<Drink> Drinks => Set<Drink>();

    public DbSet<TableSession> TableSessions => Set<TableSession>();

    public DbSet<Table> Tables => Set<Table>();

    public DbSet<TableAssignment> TableAssignments => Set<TableAssignment>();

    public DbSet<ScheduleLock> ScheduleLocks => Set<ScheduleLock>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BsmsDbContext).Assembly);
    }
}
