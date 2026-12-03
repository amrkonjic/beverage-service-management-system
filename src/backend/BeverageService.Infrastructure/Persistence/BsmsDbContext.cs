using BeverageService.Domain;
using Microsoft.EntityFrameworkCore;

namespace BeverageService.Infrastructure.Persistence;

public sealed class BsmsDbContext : DbContext
{
    public BsmsDbContext(DbContextOptions<BsmsDbContext> options)
        : base(options)
    {
    }

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<Drink> Drinks => Set<Drink>();

    public DbSet<TableSession> TableSessions => Set<TableSession>();

    public DbSet<Table> Tables => Set<Table>();

    public DbSet<ScheduleLock> ScheduleLocks => Set<ScheduleLock>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BsmsDbContext).Assembly);
    }
}
