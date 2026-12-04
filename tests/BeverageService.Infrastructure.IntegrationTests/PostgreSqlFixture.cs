using BeverageService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;

namespace BeverageService.Infrastructure.IntegrationTests;

public sealed class PostgreSqlFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine")
        .Build();

    private DbContextOptions<BsmsDbContext> _options = null!;

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        _options = new DbContextOptionsBuilder<BsmsDbContext>()
            .UseNpgsql(_container.GetConnectionString())
            .Options;

        await using var dbContext = CreateDbContext();
        await dbContext.Database.MigrateAsync();
    }

    public BsmsDbContext CreateDbContext()
    {
        return new BsmsDbContext(_options);
    }

    public async Task DisposeAsync()
    {
        await _container.DisposeAsync();
    }
}
