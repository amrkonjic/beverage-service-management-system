using BeverageService.Domain;
using BeverageService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Xml.Linq;

namespace BeverageService.Infrastructure.IntegrationTests;

[Collection(PostgreSqlCollection.Name)]
public sealed class PersistenceTests
{
    private readonly PostgreSqlFixture _fixture;

    public PersistenceTests(PostgreSqlFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task EntitiesAndEnumValuesSurviveDatabaseRoundTrip()
    {
        var table = Table.Create(NextTableNumber());
        var drink = Drink.Create("Sparkling water", 3.25m);
        var waiterId = Guid.NewGuid();
        table.AssignTo(waiterId);
        var session = TableSession.Open(table.Id, DateTimeOffset.UtcNow);
        var item = OrderItem.Create(drink.Id, drink.Name, drink.UnitPrice, 2);
        var order = Order.Create(session.Id, Guid.NewGuid().ToString("D"), [item]);
        order.Claim(waiterId);
        order.MarkDelivered(DeliveryOutcome.WithoutIssue);
        var employeeId = Guid.NewGuid();
        var closedAt = DateTimeOffset.UtcNow;
        session.Close(employeeId, closedAt, [order]);

        await using (var dbContext = _fixture.CreateDbContext())
        {
            dbContext.AddRange(table, drink, session, order);
            await dbContext.SaveChangesAsync();
        }

        await using var readContext = _fixture.CreateDbContext();
        var savedTable = await readContext.Tables.SingleAsync(item => item.Id == table.Id);
        var savedDrink = await readContext.Drinks.SingleAsync(item => item.Id == drink.Id);
        var savedSession = await readContext.TableSessions
            .SingleAsync(item => item.Id == session.Id);
        var savedOrder = await readContext.Orders
            .Include(item => item.Items)
            .SingleAsync(item => item.Id == order.Id);

        Assert.Equal(table.Number, savedTable.Number);
        Assert.Equal(table.PublicCode, savedTable.PublicCode);
        Assert.Equal(waiterId, savedTable.AssignedWaiterId);
        Assert.Equal("Sparkling water", savedDrink.Name);
        Assert.Equal(3.25m, savedDrink.UnitPrice);
        Assert.Equal(TableSessionStatus.Closed, savedSession.Status);
        Assert.Equal(table.Id, savedSession.TableId);
        Assert.Equal(employeeId, savedSession.ClosedByEmployeeId);
        Assert.Equal(OrderStatus.Delivered, savedOrder.Status);
        Assert.Equal(DeliveryOutcome.WithoutIssue, savedOrder.DeliveryOutcome);
        Assert.Equal(InterventionStatus.NotRequired, savedOrder.InterventionStatus);
        Assert.Equal(session.Id, savedOrder.TableSessionId);
        var savedItem = Assert.Single(savedOrder.Items);
        Assert.Equal(drink.Id, savedItem.DrinkId);
        Assert.Equal("Sparkling water", savedItem.DrinkName);
        Assert.Equal(3.25m, savedItem.UnitPrice);
        Assert.Equal(2, savedItem.Quantity);

        var storedOrderStatus = await readContext.Database
            .SqlQueryRaw<string>(
                "SELECT \"Status\" AS \"Value\" FROM \"Orders\" WHERE \"Id\" = {0}",
                order.Id)
            .SingleAsync();
        var storedSessionStatus = await readContext.Database
            .SqlQueryRaw<string>(
                "SELECT \"Status\" AS \"Value\" FROM \"TableSessions\" WHERE \"Id\" = {0}",
                session.Id)
            .SingleAsync();

        Assert.Equal("Delivered", storedOrderStatus);
        Assert.Equal("Closed", storedSessionStatus);

        var storedPriceColumnTypes = await readContext.Database
            .SqlQueryRaw<string>(
                """
                SELECT "table_name" || '.' || "column_name" || ':' ||
                    "data_type" || '(' || "numeric_precision"::text || ',' || "numeric_scale"::text || ')' AS "Value"
                FROM information_schema.columns
                WHERE "table_name" IN ('Drinks', 'OrderItems')
                    AND "column_name" = 'UnitPrice'
                ORDER BY "table_name"
                """)
            .ToArrayAsync();
        Assert.Equal(
            new[] { "Drinks.UnitPrice:numeric(10,2)", "OrderItems.UnitPrice:numeric(10,2)" },
            storedPriceColumnTypes);
    }

    [Fact]
    public async Task PublicCodeMustBeUnique()
    {
        var firstTable = Table.Create(NextTableNumber());
        var secondTable = Table.Create(NextTableNumber());

        await using var dbContext = _fixture.CreateDbContext();
        dbContext.Tables.AddRange(firstTable, secondTable);
        await dbContext.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE \"Tables\" SET \"PublicCode\" = {firstTable.PublicCode} WHERE \"Id\" = {secondTable.Id}"));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, exception.SqlState);
        Assert.Equal(DatabaseIndexNames.TablePublicCode, exception.ConstraintName);
    }

    [Fact]
    public async Task MigrationAssignsUniquePublicCodesToExistingTables()
    {
        await using var dbContext = _fixture.CreateDbContext();
        await dbContext.Database.MigrateAsync("20261202162225_InitialCreate");

        var existingTableId = Guid.NewGuid();
        var existingWaiterId = Guid.NewGuid();
        var existingTableNumber = NextTableNumber();
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO \"Tables\" (\"Id\", \"Number\", \"AssignedWaiterId\") VALUES ({existingTableId}, {existingTableNumber}, {existingWaiterId})");

        await dbContext.Database.MigrateAsync();

        var publicCode = await dbContext.Database
            .SqlQuery<Guid>($"SELECT \"PublicCode\" AS \"Value\" FROM \"Tables\" WHERE \"Id\" = {existingTableId}")
            .SingleAsync();
        Assert.NotEqual(Guid.Empty, publicCode);
        var migratedWaiterId = await dbContext.Database
            .SqlQuery<Guid>($"SELECT \"WaiterId\" AS \"Value\" FROM \"TableAssignments\" WHERE \"TableId\" = {existingTableId} AND \"EndedAt\" IS NULL")
            .SingleAsync();
        Assert.Equal(existingWaiterId, migratedWaiterId);
    }

    [Fact]
    public async Task IdentityMigrationCreatesStandardTablesWithoutEmployeeForeignKeys()
    {
        await using var dbContext = _fixture.CreateDbContext();
        var identityTables = await dbContext.Database
            .SqlQueryRaw<string>(
                """
                SELECT "table_name" AS "Value"
                FROM information_schema.tables
                WHERE table_schema = 'public'
                    AND "table_name" LIKE 'AspNet%'
                ORDER BY "table_name"
                """)
            .ToArrayAsync();
        Assert.Equal(
            new[]
            {
                "AspNetRoleClaims",
                "AspNetRoles",
                "AspNetUserClaims",
                "AspNetUserLogins",
                "AspNetUserRoles",
                "AspNetUserTokens",
                "AspNetUsers"
            },
            identityTables);

        var employeeForeignKeyExists = await dbContext.Database
            .SqlQueryRaw<bool>(
                """
                SELECT EXISTS (
                    SELECT 1
                    FROM information_schema.table_constraints constraint_info
                    JOIN information_schema.constraint_column_usage column_info
                        ON column_info.constraint_name = constraint_info.constraint_name
                        AND column_info.constraint_schema = constraint_info.constraint_schema
                    WHERE constraint_info.constraint_type = 'FOREIGN KEY'
                        AND constraint_info.table_schema = 'public'
                        AND constraint_info.table_name IN (
                            'Orders', 'ScheduleLocks', 'TableSessions', 'Tables')
                        AND column_info.table_name = 'AspNetUsers'
                ) AS "Value"
                """)
            .SingleAsync();
        Assert.False(employeeForeignKeyExists);
    }

    [Fact]
    public async Task AuditMigrationCreatesEntityAndOccurrenceTimeIndexes()
    {
        await using var dbContext = _fixture.CreateDbContext();
        var indexNames = await dbContext.Database
            .SqlQueryRaw<string>(
                """
                SELECT "indexname" AS "Value"
                FROM pg_indexes
                WHERE "schemaname" = 'public'
                    AND "tablename" = 'AuditEntries'
                ORDER BY "indexname"
                """)
            .ToArrayAsync();

        Assert.Contains(DatabaseIndexNames.AuditEntryEntity, indexNames);
        Assert.Contains(DatabaseIndexNames.AuditEntryOccurredAt, indexNames);
    }

    [Fact]
    public async Task OnlyOneActiveSessionPerTableIsAllowedAndCanBeReopenedAfterClose()
    {
        var table = Table.Create(NextTableNumber());
        var firstSession = TableSession.Open(table.Id, DateTimeOffset.UtcNow);

        await using (var dbContext = _fixture.CreateDbContext())
        {
            dbContext.AddRange(table, firstSession);
            await dbContext.SaveChangesAsync();
        }

        var conflictingSession = TableSession.Open(table.Id, DateTimeOffset.UtcNow);
        await using (var dbContext = _fixture.CreateDbContext())
        {
            dbContext.TableSessions.Add(conflictingSession);
            var exception = await Assert.ThrowsAsync<DbUpdateException>(
                () => dbContext.SaveChangesAsync());

            AssertUniqueViolation(exception, DatabaseIndexNames.ActiveTableSessionTableId);
        }

        await using (var dbContext = _fixture.CreateDbContext())
        {
            var sessionToClose = await dbContext.TableSessions
                .SingleAsync(item => item.Id == firstSession.Id);
            sessionToClose.Close(Guid.NewGuid(), DateTimeOffset.UtcNow, []);
            await dbContext.SaveChangesAsync();
        }

        var reopenedSession = TableSession.Open(table.Id, DateTimeOffset.UtcNow);
        await using (var dbContext = _fixture.CreateDbContext())
        {
            dbContext.TableSessions.Add(reopenedSession);
            await dbContext.SaveChangesAsync();
        }

        await using var verificationContext = _fixture.CreateDbContext();
        Assert.Equal(
            TableSessionStatus.Active,
            (await verificationContext.TableSessions
                .SingleAsync(item => item.Id == reopenedSession.Id)).Status);
    }

    [Fact]
    public async Task TableAssignmentHistoryAllowsOnlyOneActiveAssignmentPerTable()
    {
        var table = Table.Create(NextTableNumber());
        var firstWaiterId = Guid.NewGuid();
        var firstAssignedAt = DateTimeOffset.UtcNow;
        var firstAssignment = TableAssignment.Start(
            table.Id,
            firstWaiterId,
            firstAssignedAt);

        await using (var dbContext = _fixture.CreateDbContext())
        {
            dbContext.AddRange(table, firstAssignment);
            await dbContext.SaveChangesAsync();
        }

        var duplicateAssignment = TableAssignment.Start(
            table.Id,
            Guid.NewGuid(),
            firstAssignedAt.AddMinutes(1));
        await using (var dbContext = _fixture.CreateDbContext())
        {
            dbContext.TableAssignments.Add(duplicateAssignment);
            var exception = await Assert.ThrowsAsync<DbUpdateException>(
                () => dbContext.SaveChangesAsync());

            AssertUniqueViolation(
                exception,
                DatabaseIndexNames.ActiveTableAssignmentTableId);
        }

        var secondWaiterId = Guid.NewGuid();
        await using (var dbContext = _fixture.CreateDbContext())
        {
            var savedAssignment = await dbContext.TableAssignments
                .SingleAsync(assignment => assignment.Id == firstAssignment.Id);
            savedAssignment.End(firstAssignedAt.AddMinutes(1));
            dbContext.TableAssignments.Add(TableAssignment.Start(
                table.Id,
                secondWaiterId,
                firstAssignedAt.AddMinutes(1)));
            await dbContext.SaveChangesAsync();
        }

        await using var verifyContext = _fixture.CreateDbContext();
        var assignments = await verifyContext.TableAssignments
            .Where(assignment => assignment.TableId == table.Id)
            .OrderBy(assignment => assignment.AssignedAt)
            .ToArrayAsync();
        Assert.Equal(2, assignments.Length);
        Assert.Equal(firstWaiterId, assignments[0].WaiterId);
        Assert.NotNull(assignments[0].EndedAt);
        Assert.Equal(secondWaiterId, assignments[1].WaiterId);
        Assert.Null(assignments[1].EndedAt);
    }

    [Fact]
    public async Task SecondContextCannotSaveAStaleOrder()
    {
        var session = await CreateActiveSessionAsync();
        var order = Order.Create(session.Id, Guid.NewGuid().ToString("D"), [CreateOrderItem()]);
        await using (var dbContext = _fixture.CreateDbContext())
        {
            dbContext.Orders.Add(order);
            await dbContext.SaveChangesAsync();
        }

        await using var firstContext = _fixture.CreateDbContext();
        await using var secondContext = _fixture.CreateDbContext();
        var firstCopy = await firstContext.Orders.SingleAsync(item => item.Id == order.Id);
        var secondCopy = await secondContext.Orders.SingleAsync(item => item.Id == order.Id);

        firstCopy.Claim(Guid.NewGuid());
        secondCopy.Claim(Guid.NewGuid());
        await firstContext.SaveChangesAsync();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
            () => secondContext.SaveChangesAsync());
    }

    [Fact]
    public async Task DuplicateIdempotencyKeyIsRejectedByUniqueIndex()
    {
        var session = await CreateActiveSessionAsync();
        var idempotencyKey = Guid.NewGuid().ToString("D");
        var firstOrder = Order.Create(session.Id, idempotencyKey, [CreateOrderItem()]);
        var duplicateOrder = Order.Create(session.Id, idempotencyKey, [CreateOrderItem()]);

        await using var dbContext = _fixture.CreateDbContext();
        dbContext.Orders.AddRange(firstOrder, duplicateOrder);
        var exception = await Assert.ThrowsAsync<DbUpdateException>(
            () => dbContext.SaveChangesAsync());

        AssertUniqueViolation(exception, DatabaseIndexNames.OrderIdempotencyKey);
    }

    [Fact]
    public void DomainAssemblyDoesNotReferenceEntityFrameworkCoreOrNpgsql()
    {
        var referencedAssemblies = typeof(Order).Assembly.GetReferencedAssemblies();
        var domainProjectFile = Path.Combine(AppContext.BaseDirectory, "BeverageService.Domain.csproj");
        var domainProject = XDocument.Load(domainProjectFile);
        var packageReferences = domainProject
            .Descendants("PackageReference")
            .Select(reference => (string?)reference.Attribute("Include"))
            .Where(include => include is not null);

        Assert.DoesNotContain(
            packageReferences,
            include => include!.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
        Assert.DoesNotContain(
            packageReferences,
            include => string.Equals(include, "Npgsql", StringComparison.Ordinal));
        Assert.DoesNotContain(
            referencedAssemblies,
            reference => reference.Name?.StartsWith(
                "Microsoft.EntityFrameworkCore",
                StringComparison.Ordinal) == true);
        Assert.DoesNotContain(
            referencedAssemblies,
            reference => string.Equals(reference.Name, "Npgsql", StringComparison.Ordinal));
    }

    private async Task<TableSession> CreateActiveSessionAsync()
    {
        var table = Table.Create(NextTableNumber());
        var session = TableSession.Open(table.Id, DateTimeOffset.UtcNow);

        await using var dbContext = _fixture.CreateDbContext();
        dbContext.AddRange(table, session);
        await dbContext.SaveChangesAsync();
        return session;
    }

    private static int NextTableNumber()
    {
        return Random.Shared.Next(1, int.MaxValue);
    }

    private static OrderItem CreateOrderItem()
    {
        return OrderItem.Create(Guid.NewGuid(), "Water", 2m, 1);
    }

    private static void AssertUniqueViolation(DbUpdateException exception, string constraintName)
    {
        var postgresException = Assert.IsType<PostgresException>(exception.InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, postgresException.SqlState);
        Assert.Equal(constraintName, postgresException.ConstraintName);
    }
}
