using BeverageService.Domain;
using BeverageService.Infrastructure.Identity;
using BeverageService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BeverageService.Api.Services;

public static class DevelopmentDataSeeder
{
    public static async Task SeedAsync(
        BsmsDbContext dbContext,
        UserManager<Employee> userManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        IConfiguration configuration,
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

        await SeedEmployeesAsync(userManager, roleManager, configuration, logger);
        await SeedTableAssignmentsAsync(dbContext, userManager, logger, cancellationToken);
    }

    private static async Task SeedTableAssignmentsAsync(
        BsmsDbContext dbContext,
        UserManager<Employee> userManager,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var waiterNames = new[]
        {
            "waiter1@bsms.local",
            "waiter2@bsms.local",
            "waiter3@bsms.local"
        };
        var waiters = new Employee?[waiterNames.Length];
        for (var index = 0; index < waiterNames.Length; index++)
        {
            waiters[index] = await userManager.FindByNameAsync(waiterNames[index]);
        }

        if (waiters.Any(waiter => waiter is null))
        {
            logger.LogWarning(
                "Development table assignments were not created because all three seeded waiter accounts are required.");
            return;
        }

        var tables = await dbContext.Tables
            .Where(table => table.Number >= 1 && table.Number <= 10)
            .OrderBy(table => table.Number)
            .ToArrayAsync(cancellationToken);
        var changed = false;
        var assignedAt = DateTimeOffset.UtcNow;
        for (var index = 0; index < tables.Length; index++)
        {
            var table = tables[index];
            if (table.AssignedWaiterId is not null)
            {
                continue;
            }

            var waiterIndex = table.Number switch
            {
                <= 4 => 0,
                <= 7 => 1,
                _ => 2
            };
            table.AssignTo(waiters[waiterIndex]!.Id);
            dbContext.TableAssignments.Add(TableAssignment.Start(
                table.Id,
                waiters[waiterIndex]!.Id,
                assignedAt));
            changed = true;
        }

        if (changed)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private static async Task SeedEmployeesAsync(
        UserManager<Employee> userManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        IConfiguration configuration,
        ILogger logger)
    {
        foreach (var role in new[] { EmployeeRoles.Waiter, EmployeeRoles.Manager })
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                EnsureSucceeded(await roleManager.CreateAsync(new IdentityRole<Guid>(role)), $"Creating role '{role}'");
            }
        }

        var defaultPassword = configuration["Seed:DefaultPassword"];
        if (string.IsNullOrWhiteSpace(defaultPassword))
        {
            logger.LogWarning(
                "Development employee accounts were not created. Set Seed:DefaultPassword with dotnet user-secrets.");
            return;
        }

        var employees = new[]
        {
            (UserName: "manager@bsms.local", DisplayName: "Development Manager", Role: EmployeeRoles.Manager),
            (UserName: "waiter1@bsms.local", DisplayName: "Development Waiter 1", Role: EmployeeRoles.Waiter),
            (UserName: "waiter2@bsms.local", DisplayName: "Development Waiter 2", Role: EmployeeRoles.Waiter),
            (UserName: "waiter3@bsms.local", DisplayName: "Development Waiter 3", Role: EmployeeRoles.Waiter)
        };

        foreach (var seed in employees)
        {
            var employee = await userManager.FindByNameAsync(seed.UserName);
            if (employee is null)
            {
                employee = new Employee
                {
                    UserName = seed.UserName,
                    Email = seed.UserName,
                    EmailConfirmed = true,
                    LockoutEnabled = true,
                    DisplayName = seed.DisplayName,
                    IsActive = true
                };
                EnsureSucceeded(
                    await userManager.CreateAsync(employee, defaultPassword),
                    $"Creating development account '{seed.UserName}'");
            }

            if (!await userManager.IsInRoleAsync(employee, seed.Role))
            {
                EnsureSucceeded(
                    await userManager.AddToRoleAsync(employee, seed.Role),
                    $"Assigning role '{seed.Role}' to development account '{seed.UserName}'");
            }
        }
    }

    private static void EnsureSucceeded(IdentityResult result, string operation)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"{operation} failed: {string.Join("; ", result.Errors.Select(error => error.Description))}");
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
