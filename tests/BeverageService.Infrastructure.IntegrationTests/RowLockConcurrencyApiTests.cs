using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Diagnostics;
using BeverageService.Api.Models;
using BeverageService.Api.Services;
using BeverageService.Domain;
using BeverageService.Infrastructure.Auditing;
using BeverageService.Infrastructure.Identity;
using BeverageService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace BeverageService.Infrastructure.IntegrationTests;

[Collection(PostgreSqlCollection.Name)]
public sealed class RowLockConcurrencyApiTests(PostgreSqlFixture fixture)
{
    private const string Password = "C5!Passw0rd";

    [Fact]
    public async Task ReassignmentWaitsForTakeShareLockAndTakeRechecksTheNewOwner()
    {
        using var factory = CreateFactory(lockTimeoutMilliseconds: 15_000);
        using var client = factory.CreateClient();
        var waiterA = await CreateEmployeeAsync(factory, "Waiter A", EmployeeRoles.Waiter);
        var waiterB = await CreateEmployeeAsync(factory, "Waiter B", EmployeeRoles.Waiter);
        var table = CreateAssignedTable(NextTableNumber(), waiterA.Id);
        var session = TableSession.Open(table.Id, factory.Clock.GetUtcNow());
        var order = CreateOrder(session.Id);
        await SaveAsync(
            table,
            TableAssignment.Start(table.Id, waiterA.Id, factory.Clock.GetUtcNow()),
            session,
            order);
        var waiterToken = await LoginAsync(client, waiterA);

        await using var lockOwner = await BeginTableLockAsync(table.Id, "UPDATE");
        await UpdateAssignedWaiterAsync(lockOwner, table.Id, waiterB.Id);

        var takeTask = TakeAsync(client, order.Id, waiterToken);
        await AssertRequestWaitsAsync(takeTask, lockOwner.BackendProcessId);
        await lockOwner.Transaction.CommitAsync();
        await lockOwner.DisposeAsync();

        using var response = await takeTask;
        Assert.True(response.StatusCode == HttpStatusCode.Forbidden,
            $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        await using var verifyContext = fixture.CreateDbContext();
        Assert.Equal(OrderStatus.New, (await verifyContext.Orders
            .SingleAsync(candidate => candidate.Id == order.Id)).Status);
        Assert.False(await verifyContext.AuditEntries.AnyAsync(entry =>
            entry.EntityId == order.Id && entry.Action == AuditActions.OrderTaken));
    }

    [Fact]
    public async Task ReassignmentWaitsForTakeShareLockThenTransfersClaimedOrder()
    {
        using var factory = CreateFactory(lockTimeoutMilliseconds: 15_000);
        using var client = factory.CreateClient();
        var waiterA = await CreateEmployeeAsync(factory, "Waiter A", EmployeeRoles.Waiter);
        var waiterB = await CreateEmployeeAsync(factory, "Waiter B", EmployeeRoles.Waiter);
        var manager = await CreateEmployeeAsync(factory, "Manager", EmployeeRoles.Manager);
        var table = CreateAssignedTable(NextTableNumber(), waiterA.Id);
        var session = TableSession.Open(table.Id, factory.Clock.GetUtcNow());
        var order = CreateOrder(session.Id);
        order.Claim(waiterA.Id);
        await SaveAsync(
            table,
            TableAssignment.Start(table.Id, waiterA.Id, factory.Clock.GetUtcNow()),
            session,
            order);
        var managerToken = await LoginAsync(client, manager);

        await using var lockOwner = await BeginTableLockAsync(table.Id, "SHARE");
        var reassignmentTask = AssignTablesAsync(client, managerToken, waiterB.Id, table.Id);
        await AssertRequestWaitsAsync(reassignmentTask, lockOwner.BackendProcessId);
        await lockOwner.Transaction.CommitAsync();
        await lockOwner.DisposeAsync();

        using var response = await reassignmentTask;
        Assert.True(response.StatusCode == HttpStatusCode.OK,
            $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        await using var verifyContext = fixture.CreateDbContext();
        Assert.Equal(
            waiterB.Id,
            (await verifyContext.Tables.SingleAsync(candidate => candidate.Id == table.Id))
                .AssignedWaiterId);
        Assert.Equal(
            waiterB.Id,
            (await verifyContext.Orders.SingleAsync(candidate => candidate.Id == order.Id))
                .ClaimedByWaiterId);
    }

    [Fact]
    public async Task GuestOrderWaitsForSessionClosureThenRejectsClosedSession()
    {
        using var factory = CreateFactory(lockTimeoutMilliseconds: 15_000);
        using var client = factory.CreateClient();
        var table = Table.Create(NextTableNumber());
        var session = TableSession.Open(table.Id, factory.Clock.GetUtcNow());
        var drink = Drink.Create($"Water-{Guid.NewGuid():N}", 2m);
        await SaveAsync(table, session, drink);
        var guestToken = GetGuestToken(factory, table.Id, session.Id);

        await using var lockOwner = await BeginSessionLockAsync(session.Id, "UPDATE");
        await CloseSessionRowAsync(lockOwner, session.Id, factory.Clock.GetUtcNow());

        var orderTask = PostGuestOrderAsync(client, guestToken, drink.Id);
        await AssertRequestWaitsAsync(orderTask, lockOwner.BackendProcessId);
        await lockOwner.Transaction.CommitAsync();
        await lockOwner.DisposeAsync();

        using var response = await orderTask;
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await using var verifyContext = fixture.CreateDbContext();
        Assert.Equal(
            TableSessionStatus.Closed,
            (await verifyContext.TableSessions.SingleAsync(candidate => candidate.Id == session.Id))
                .Status);
        Assert.False(await verifyContext.Orders.AnyAsync(order =>
            order.TableSessionId == session.Id));
    }

    [Fact]
    public async Task LockTimeoutReturnsConflictInsteadOfServerError()
    {
        using var factory = CreateFactory(lockTimeoutMilliseconds: 200);
        using var client = factory.CreateClient();
        var waiter = await CreateEmployeeAsync(factory, "Waiter", EmployeeRoles.Waiter);
        var table = CreateAssignedTable(NextTableNumber(), waiter.Id);
        var session = TableSession.Open(table.Id, factory.Clock.GetUtcNow());
        var order = CreateOrder(session.Id);
        await SaveAsync(
            table,
            TableAssignment.Start(table.Id, waiter.Id, factory.Clock.GetUtcNow()),
            session,
            order);
        var waiterToken = await LoginAsync(client, waiter);

        await using var lockOwner = await BeginTableLockAsync(table.Id, "UPDATE");
        using var response = await TakeAsync(client, order.Id, waiterToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(
            "try again",
            await response.Content.ReadAsStringAsync(),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TenOverlappingOppositeOrderReassignmentsDoNotDeadlock()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var currentWaiter = await CreateEmployeeAsync(factory, "Current", EmployeeRoles.Waiter);
        var waiterA = await CreateEmployeeAsync(factory, "Target A", EmployeeRoles.Waiter);
        var waiterB = await CreateEmployeeAsync(factory, "Target B", EmployeeRoles.Waiter);
        var manager = await CreateEmployeeAsync(factory, "Manager", EmployeeRoles.Manager);
        var managerToken = await LoginAsync(client, manager);

        for (var attempt = 0; attempt < 10; attempt++)
        {
            var tableA = CreateAssignedTable(NextTableNumber(), currentWaiter.Id);
            var tableB = CreateAssignedTable(NextTableNumber(), currentWaiter.Id);
            var sessionA = TableSession.Open(tableA.Id, factory.Clock.GetUtcNow());
            var sessionB = TableSession.Open(tableB.Id, factory.Clock.GetUtcNow());
            var orderA = CreateOrder(sessionA.Id);
            orderA.Claim(currentWaiter.Id);
            var orderB = CreateOrder(sessionB.Id);
            orderB.Claim(currentWaiter.Id);
            await SaveAsync(
                tableA,
                tableB,
                TableAssignment.Start(tableA.Id, currentWaiter.Id, factory.Clock.GetUtcNow()),
                TableAssignment.Start(tableB.Id, currentWaiter.Id, factory.Clock.GetUtcNow()),
                sessionA,
                sessionB,
                orderA,
                orderB);

            var gate = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var firstTask = AssignAfterGateAsync(
                gate.Task,
                client,
                managerToken,
                waiterA.Id,
                tableA.Id,
                tableB.Id);
            var secondTask = AssignAfterGateAsync(
                gate.Task,
                client,
                managerToken,
                waiterB.Id,
                tableB.Id,
                tableA.Id);
            gate.SetResult(true);
            using var firstResponse = await firstTask;
            using var secondResponse = await secondTask;

            Assert.DoesNotContain(
                new[] { firstResponse.StatusCode, secondResponse.StatusCode },
                status => (int)status >= 500);
            Assert.Contains(
                firstResponse.StatusCode,
                new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });
            Assert.Contains(
                secondResponse.StatusCode,
                new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });

            await using var verifyContext = fixture.CreateDbContext();
            var currentTableA = await verifyContext.Tables
                .SingleAsync(candidate => candidate.Id == tableA.Id);
            var currentTableB = await verifyContext.Tables
                .SingleAsync(candidate => candidate.Id == tableB.Id);
            Assert.Equal(currentTableA.AssignedWaiterId,
                (await verifyContext.Orders.SingleAsync(candidate => candidate.Id == orderA.Id))
                    .ClaimedByWaiterId);
            Assert.Equal(currentTableB.AssignedWaiterId,
                (await verifyContext.Orders.SingleAsync(candidate => candidate.Id == orderB.Id))
                    .ClaimedByWaiterId);
        }
    }

    [Fact]
    public async Task TenMixedWorkflowStressRunsPreserveAssignmentAndSessionInvariants()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiterA = await CreateEmployeeAsync(factory, "Waiter A", EmployeeRoles.Waiter);
        var waiterB = await CreateEmployeeAsync(factory, "Waiter B", EmployeeRoles.Waiter);
        var manager = await CreateEmployeeAsync(factory, "Manager", EmployeeRoles.Manager);
        var waiterToken = await LoginAsync(client, waiterA);
        var managerToken = await LoginAsync(client, manager);

        for (var attempt = 0; attempt < 10; attempt++)
        {
            var now = factory.Clock.GetUtcNow();
            var activeTable = CreateAssignedTable(NextTableNumber(), waiterA.Id);
            var closeRaceTable = CreateAssignedTable(NextTableNumber(), waiterA.Id);
            var activeSession = TableSession.Open(activeTable.Id, now);
            var closeRaceSession = TableSession.Open(closeRaceTable.Id, now);
            var activeOrders = Enumerable.Range(0, 3)
                .Select(_ => CreateOrder(activeSession.Id))
                .ToArray();
            var drink = Drink.Create($"Stress-{attempt}-{Guid.NewGuid():N}", 1m);
            await SaveAsync(new object[]
                {
                activeTable,
                closeRaceTable,
                TableAssignment.Start(activeTable.Id, waiterA.Id, now),
                TableAssignment.Start(closeRaceTable.Id, waiterA.Id, now),
                activeSession,
                closeRaceSession,
                drink
            }.Concat(activeOrders).ToArray());

            var closeRaceGuestToken = GetGuestToken(factory, closeRaceTable.Id, closeRaceSession.Id);
            var gate = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var operations = new List<Task<HttpResponseMessage>>();
            operations.AddRange(activeOrders.Select(order =>
                SendAfterGateAsync(gate.Task, () => TakeAsync(client, order.Id, waiterToken))));
            operations.Add(AssignAfterGateAsync(
                gate.Task,
                client,
                managerToken,
                waiterB.Id,
                activeTable.Id));
            operations.Add(SendAfterGateAsync(
                gate.Task,
                () => CloseSessionAsync(client, activeSession.Id, managerToken)));
            operations.Add(SendAfterGateAsync(
                gate.Task,
                () => CloseSessionAsync(client, closeRaceSession.Id, managerToken)));
            operations.Add(SendAfterGateAsync(
                gate.Task,
                () => PostGuestOrderAsync(client, closeRaceGuestToken, drink.Id)));
            gate.SetResult(true);

            var responses = await Task.WhenAll(operations);
            Assert.DoesNotContain(responses, response => (int)response.StatusCode >= 500);
            foreach (var response in responses)
            {
                response.Dispose();
            }

            await using var verifyContext = fixture.CreateDbContext();
            var assignedWaiterId = (await verifyContext.Tables
                .SingleAsync(candidate => candidate.Id == activeTable.Id)).AssignedWaiterId;
            Assert.Equal(waiterB.Id, assignedWaiterId);
            var claimedOrders = await verifyContext.Orders
                .Where(order => activeOrders.Select(item => item.Id).Contains(order.Id)
                    && order.Status == OrderStatus.InProgress)
                .ToArrayAsync();
            Assert.All(claimedOrders, order => Assert.Equal(assignedWaiterId, order.ClaimedByWaiterId));

            var finalCloseRaceSession = await verifyContext.TableSessions
                .SingleAsync(candidate => candidate.Id == closeRaceSession.Id);
            var closeRaceOrders = await verifyContext.Orders
                .Where(order => order.TableSessionId == closeRaceSession.Id)
                .ToArrayAsync();
            if (finalCloseRaceSession.Status == TableSessionStatus.Closed)
            {
                Assert.Empty(closeRaceOrders);
            }

            Assert.All(closeRaceOrders, order =>
                Assert.True(order.CreatedAt <= finalCloseRaceSession.ClosedAt
                    || finalCloseRaceSession.Status == TableSessionStatus.Active));
        }
    }

    private GuestApiFactory CreateFactory(int lockTimeoutMilliseconds = 5_000)
    {
        return new GuestApiFactory(
            fixture.ConnectionString,
            lockTimeoutMilliseconds: lockTimeoutMilliseconds);
    }

    private async Task<Employee> CreateEmployeeAsync(
        GuestApiFactory factory,
        string displayName,
        string role)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Employee>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        if (!await roleManager.RoleExistsAsync(role))
        {
            var roleResult = await roleManager.CreateAsync(new IdentityRole<Guid>(role));
            Assert.True(roleResult.Succeeded);
        }

        var userName = $"c5-{Guid.NewGuid():N}@bsms.local";
        var employee = new Employee
        {
            UserName = userName,
            Email = userName,
            EmailConfirmed = true,
            LockoutEnabled = true,
            DisplayName = displayName,
            IsActive = true
        };
        var createResult = await userManager.CreateAsync(employee, Password);
        Assert.True(createResult.Succeeded, string.Join(
            "; ",
            createResult.Errors.Select(error => error.Description)));
        var roleResultAssignment = await userManager.AddToRoleAsync(employee, role);
        Assert.True(roleResultAssignment.Succeeded, string.Join(
            "; ",
            roleResultAssignment.Errors.Select(error => error.Description)));
        return employee;
    }

    private async Task<string> LoginAsync(HttpClient client, Employee employee)
    {
        var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new { userName = employee.UserName, password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = await response.Content.ReadFromJsonAsync<EmployeeLoginResponse>();
        Assert.NotNull(login);
        return login.AccessToken;
    }

    private async Task SaveAsync(params object[] entities)
    {
        await using var dbContext = fixture.CreateDbContext();
        dbContext.AddRange(entities);
        await dbContext.SaveChangesAsync();
    }

    private async Task<LockedRowTransaction> BeginTableLockAsync(Guid tableId, string mode)
    {
        return await BeginLockedRowTransactionAsync(
            "Tables",
            tableId,
            mode);
    }

    private async Task<LockedRowTransaction> BeginSessionLockAsync(Guid sessionId, string mode)
    {
        return await BeginLockedRowTransactionAsync(
            "TableSessions",
            sessionId,
            mode);
    }

    private async Task<LockedRowTransaction> BeginLockedRowTransactionAsync(
        string tableName,
        Guid rowId,
        string mode)
    {
        Assert.Contains(mode, new[] { "UPDATE", "SHARE" });
        var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        var transaction = await connection.BeginTransactionAsync();
        await using var backendCommand = new NpgsqlCommand(
            "SELECT pg_backend_pid()",
            connection,
            transaction);
        var backendProcessId = (int)(await backendCommand.ExecuteScalarAsync())!;
        await using var command = new NpgsqlCommand(
            $"SELECT \"Id\" FROM \"{tableName}\" WHERE \"Id\" = @id FOR {mode}",
            connection,
            transaction);
        command.Parameters.AddWithValue("id", rowId);
        Assert.Equal(rowId, await command.ExecuteScalarAsync());
        return new LockedRowTransaction(connection, transaction, backendProcessId);
    }

    private static async Task UpdateAssignedWaiterAsync(
        LockedRowTransaction owner,
        Guid tableId,
        Guid waiterId)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE \"Tables\" SET \"AssignedWaiterId\" = @waiterId WHERE \"Id\" = @tableId",
            owner.Connection,
            owner.Transaction);
        command.Parameters.AddWithValue("waiterId", waiterId);
        command.Parameters.AddWithValue("tableId", tableId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    private static async Task CloseSessionRowAsync(
        LockedRowTransaction owner,
        Guid sessionId,
        DateTimeOffset closedAt)
    {
        await using var command = new NpgsqlCommand(
            """
            UPDATE "TableSessions"
            SET "Status" = 'Closed',
                "ClosedAt" = @closedAt,
                "ClosedByEmployeeId" = @employeeId
            WHERE "Id" = @sessionId
            """,
            owner.Connection,
            owner.Transaction);
        command.Parameters.AddWithValue("closedAt", closedAt);
        command.Parameters.AddWithValue("employeeId", Guid.NewGuid());
        command.Parameters.AddWithValue("sessionId", sessionId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    private async Task AssertRequestWaitsAsync(
        Task<HttpResponseMessage> request,
        int blockingBackendId)
    {
        var started = Stopwatch.StartNew();
        while (started.Elapsed < TimeSpan.FromSeconds(10)
            && !IsBlockedByBackend(blockingBackendId))
        {
            Thread.Sleep(25);
        }

        Assert.True(
            IsBlockedByBackend(blockingBackendId),
            "The API request did not reach PostgreSQL and wait on the test-held row lock.");
        Thread.Sleep(500);
        Assert.False(
            request.IsCompleted,
            "The API request completed while the test transaction still held its row lock.");
    }

    private bool IsBlockedByBackend(int blockingBackendId)
    {
        using var connection = new NpgsqlConnection(fixture.ConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT 1
                FROM pg_stat_activity
                WHERE datname = current_database()
                    AND state = 'active'
                    AND pid <> pg_backend_pid()
                    AND @blockingBackendId = ANY (pg_blocking_pids(pid))
            )
            """,
            connection);
        command.Parameters.AddWithValue("blockingBackendId", blockingBackendId);
        return (bool)command.ExecuteScalar()!;
    }

    private static Task<HttpResponseMessage> TakeAsync(
        HttpClient client,
        Guid orderId,
        string token)
    {
        return SendAsync(
            client,
            HttpMethod.Post,
            $"/api/waiter/orders/{orderId:D}/take",
            token);
    }

    private static Task<HttpResponseMessage> AssignTablesAsync(
        HttpClient client,
        string managerToken,
        Guid waiterId,
        params Guid[] tableIds)
    {
        return SendAsync(
            client,
            HttpMethod.Post,
            "/api/manager/table-assignments",
            managerToken,
            new ManagerTableAssignmentRequest(waiterId, tableIds));
    }

    private static Task<HttpResponseMessage> CloseSessionAsync(
        HttpClient client,
        Guid sessionId,
        string token)
    {
        return SendAsync(
            client,
            HttpMethod.Post,
            $"/api/sessions/{sessionId:D}/close",
            token);
    }

    private static async Task<HttpResponseMessage> PostGuestOrderAsync(
        HttpClient client,
        string token,
        Guid drinkId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/guest/orders")
        {
            Content = JsonContent.Create(new[] { new GuestOrderItemRequest(drinkId, 1) })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string? token,
        object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> AssignAfterGateAsync(
        Task<bool> gate,
        HttpClient client,
        string managerToken,
        Guid waiterId,
        params Guid[] tableIds)
    {
        return SendAfterGateAsync(
            gate,
            () => AssignTablesAsync(client, managerToken, waiterId, tableIds));
    }

    private static Task<HttpResponseMessage> SendAfterGateAsync(
        Task<bool> gate,
        Func<Task<HttpResponseMessage>> send)
    {
        return SendAfterGateCoreAsync(gate, send);
    }

    private static async Task<HttpResponseMessage> SendAfterGateCoreAsync(
        Task<bool> gate,
        Func<Task<HttpResponseMessage>> send)
    {
        await gate;
        return await send();
    }

    private static string GetGuestToken(GuestApiFactory factory, Guid tableId, Guid sessionId)
    {
        using var scope = factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<GuestTokenService>()
            .IssueSessionToken(tableId, sessionId)
            .AccessToken;
    }

    private static Table CreateAssignedTable(int number, Guid waiterId)
    {
        var table = Table.Create(number);
        table.AssignTo(waiterId);
        return table;
    }

    private static Order CreateOrder(Guid sessionId)
    {
        return Order.Create(
            sessionId,
            Guid.NewGuid().ToString("D"),
            [OrderItem.Create(Guid.NewGuid(), "Water", 2m, 1)]);
    }

    private static int NextTableNumber()
    {
        return Random.Shared.Next(300_000, int.MaxValue);
    }

    private sealed class LockedRowTransaction(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int backendProcessId) : IAsyncDisposable
    {
        public NpgsqlConnection Connection { get; } = connection;

        public NpgsqlTransaction Transaction { get; } = transaction;

        public int BackendProcessId { get; } = backendProcessId;

        public async ValueTask DisposeAsync()
        {
            await Transaction.DisposeAsync();
            await Connection.DisposeAsync();
        }
    }
}
