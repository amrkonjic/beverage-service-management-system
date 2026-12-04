using BeverageService.Domain;
using BeverageService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BeverageService.Api.Services;

public static class DevelopmentDataSeeder
{
    public static async Task SeedAsync(
        BsmsDbContext dbContext,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        if (!await HasApplicationDataAsync(dbContext, cancellationToken))
        {
            var tables = Enumerable.Range(1, 10)
                .Select(Table.Create)
                .ToArray();
            var drinks = new[]
            {
                Drink.Create("Still water", 2.50m),
                Drink.Create("Sparkling water", 3.00m),
                Drink.Create("Cola", 3.50m),
                Drink.Create("Orange juice", 4.00m),
                Drink.Create("Lemonade", 3.75m),
                Drink.Create("Iced tea", 3.50m),
                Drink.Create("Espresso", 3.00m)
            };

            dbContext.AddRange(tables);
            dbContext.AddRange(drinks);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var existingTables = await dbContext.Tables
            .AsNoTracking()
            .OrderBy(table => table.Number)
            .ToArrayAsync(cancellationToken);
        foreach (var table in existingTables)
        {
            logger.LogInformation(
                "Development table {TableNumber} PublicCode: {PublicCode}",
                table.Number,
                table.PublicCode);
        }
    }

    private static async Task<bool> HasApplicationDataAsync(
        BsmsDbContext dbContext,
        CancellationToken cancellationToken)
    {
        return await dbContext.Tables.AnyAsync(cancellationToken)
            || await dbContext.Drinks.AnyAsync(cancellationToken)
            || await dbContext.TableSessions.AnyAsync(cancellationToken)
            || await dbContext.Orders.AnyAsync(cancellationToken)
            || await dbContext.ScheduleLocks.AnyAsync(cancellationToken);
    }
}
