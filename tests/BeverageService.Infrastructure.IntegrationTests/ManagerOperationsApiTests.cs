using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BeverageService.Api.Models;
using BeverageService.Api.Services;
using BeverageService.Domain;
using BeverageService.Infrastructure.Auditing;
using BeverageService.Infrastructure.Identity;
using BeverageService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BeverageService.Infrastructure.IntegrationTests;

[Collection(PostgreSqlCollection.Name)]
public sealed class ManagerOperationsApiTests(PostgreSqlFixture fixture)
{
    private const string Password = "C4!Passw0rd";

    [Fact]
    public async Task AssignmentsTransferInProgressOrdersAndUpdateWaiterVisibility()
    {
        await ResetApplicationDataAsync();
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var oldWaiter = await CreateEmployeeAsync(factory, "Old Waiter", EmployeeRoles.Waiter);
        var newWaiter = await CreateEmployeeAsync(factory, "New Waiter", EmployeeRoles.Waiter);
        var manager = await CreateEmployeeAsync(factory, "Manager", EmployeeRoles.Manager);
        var now = factory.Clock.GetUtcNow();

        var firstTable = CreateAssignedTable(NextTableNumber(), oldWaiter.Id);
        var secondTable = CreateAssignedTable(NextTableNumber(), oldWaiter.Id);
        var previouslyUnassignedTable = Table.Create(NextTableNumber());
        var firstSession = TableSession.Open(firstTable.Id, now);
        var secondSession = TableSession.Open(secondTable.Id, now);
        var thirdSession = TableSession.Open(previouslyUnassignedTable.Id, now);
        var incomingOrder = CreateOrder(firstSession.Id);
        var newlyAssignedIncomingOrder = CreateOrder(thirdSession.Id);
        var firstClaimedOrder = CreateOrder(firstSession.Id);
        firstClaimedOrder.Claim(oldWaiter.Id);
        var secondClaimedOrder = CreateOrder(secondSession.Id);
        secondClaimedOrder.Claim(oldWaiter.Id);
        var deliveredOrder = CreateOrder(firstSession.Id);
        deliveredOrder.Claim(oldWaiter.Id);
        deliveredOrder.MarkDelivered(DeliveryOutcome.WithoutIssue);
        await SaveAsync(
            firstTable,
            secondTable,
            previouslyUnassignedTable,
            TableAssignment.Start(
                firstTable.Id,
                oldWaiter.Id,
                now.AddHours(-1)),
            TableAssignment.Start(
                secondTable.Id,
                oldWaiter.Id,
                now.AddHours(-1)),
            firstSession,
            secondSession,
            thirdSession,
            incomingOrder,
            newlyAssignedIncomingOrder,
            firstClaimedOrder,
            secondClaimedOrder,
            deliveredOrder);

        var managerToken = await LoginAsync(client, manager);
        var response = await AssignTablesAsync(
            client,
            managerToken,
            newWaiter.Id,
            firstTable.Id,
            secondTable.Id,
            previouslyUnassignedTable.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var assignments = await response.Content.ReadFromJsonAsync<ManagerTableAssignmentResponse[]>();
        Assert.NotNull(assignments);
        Assert.Equal(3, assignments.Length);
        Assert.All(assignments, item => Assert.Equal(newWaiter.Id, item.AssignedWaiterId));
        Assert.Equal(1, Assert.Single(assignments, item => item.TableId == firstTable.Id)
            .TransferredOrderCount);
        Assert.Equal(1, Assert.Single(assignments, item => item.TableId == secondTable.Id)
            .TransferredOrderCount);
        Assert.Equal(0, Assert.Single(assignments, item => item.TableId == previouslyUnassignedTable.Id)
            .TransferredOrderCount);

        await using (var verifyContext = fixture.CreateDbContext())
        {
            Assert.Equal(
                newWaiter.Id,
                (await verifyContext.Tables.SingleAsync(table => table.Id == firstTable.Id))
                    .AssignedWaiterId);
            Assert.Equal(
                newWaiter.Id,
                (await verifyContext.Tables.SingleAsync(table => table.Id == secondTable.Id))
                    .AssignedWaiterId);
            Assert.Equal(
                newWaiter.Id,
                (await verifyContext.Tables.SingleAsync(table =>
                    table.Id == previouslyUnassignedTable.Id)).AssignedWaiterId);
            Assert.Equal(
                newWaiter.Id,
                (await verifyContext.Orders.SingleAsync(order => order.Id == firstClaimedOrder.Id))
                    .ClaimedByWaiterId);
            Assert.Equal(
                newWaiter.Id,
                (await verifyContext.Orders.SingleAsync(order => order.Id == secondClaimedOrder.Id))
                    .ClaimedByWaiterId);
            Assert.Equal(
                oldWaiter.Id,
                (await verifyContext.Orders.SingleAsync(order => order.Id == deliveredOrder.Id))
                    .ClaimedByWaiterId);
            Assert.Equal(
                DeliveryOutcome.WithoutIssue,
                (await verifyContext.Orders.SingleAsync(order => order.Id == deliveredOrder.Id))
                    .DeliveryOutcome);

            var history = await verifyContext.TableAssignments
                .Where(assignment => assignment.TableId == firstTable.Id)
                .OrderBy(assignment => assignment.AssignedAt)
                .ToArrayAsync();
            Assert.Equal(2, history.Length);
            Assert.Equal(oldWaiter.Id, history[0].WaiterId);
            Assert.NotNull(history[0].EndedAt);
            Assert.Equal(newWaiter.Id, history[1].WaiterId);
            Assert.Null(history[1].EndedAt);

            var reassignmentAudits = await verifyContext.AuditEntries
                .Where(entry => entry.Action == AuditActions.TableReassigned)
                .ToArrayAsync();
            Assert.Equal(2, reassignmentAudits.Length);
            Assert.All(reassignmentAudits, audit =>
            {
                Assert.Equal(manager.Id, audit.ActorEmployeeId);
                Assert.Contains(oldWaiter.Id.ToString("D"), audit.Details);
                Assert.Contains(newWaiter.Id.ToString("D"), audit.Details);
                Assert.DoesNotContain("Old Waiter", audit.Details);
                Assert.DoesNotContain("New Waiter", audit.Details);
            });
            Assert.Equal(1, await verifyContext.AuditEntries.CountAsync(entry =>
                entry.Action == AuditActions.TableAssigned
                && entry.TableId == previouslyUnassignedTable.Id));
            Assert.Equal(2, await verifyContext.AuditEntries.CountAsync(entry =>
                entry.Action == AuditActions.OrderResponsibilityTransferred));
        }

        var oldWaiterToken = await LoginAsync(client, oldWaiter);
        var newWaiterToken = await LoginAsync(client, newWaiter);
        var oldOrders = await GetWaiterOrdersAsync(client, oldWaiterToken);
        var newOrders = await GetWaiterOrdersAsync(client, newWaiterToken);
        Assert.Empty(oldOrders.Incoming);
        Assert.Empty(oldOrders.InProgress);
        Assert.Contains(newOrders.Incoming, order => order.OrderId == incomingOrder.Id);
        Assert.Contains(newOrders.Incoming, order =>
            order.OrderId == newlyAssignedIncomingOrder.Id);
        Assert.Contains(newOrders.InProgress, order => order.OrderId == firstClaimedOrder.Id);
        Assert.Contains(newOrders.InProgress, order => order.OrderId == secondClaimedOrder.Id);
        Assert.DoesNotContain(newOrders.InProgress, order => order.OrderId == deliveredOrder.Id);
    }

    [Fact]
    public async Task AssignmentValidationIsAllOrNothingAndRejectsInvalidWaiters()
    {
        await ResetApplicationDataAsync();
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var currentWaiter = await CreateEmployeeAsync(factory, "Current", EmployeeRoles.Waiter);
        var targetWaiter = await CreateEmployeeAsync(factory, "Target", EmployeeRoles.Waiter);
        var inactiveWaiter = await CreateEmployeeAsync(
            factory,
            "Inactive",
            false,
            EmployeeRoles.Waiter);
        var manager = await CreateEmployeeAsync(factory, "Manager", EmployeeRoles.Manager);
        var managerToken = await LoginAsync(client, manager);
        var now = factory.Clock.GetUtcNow();
        var firstTable = CreateAssignedTable(NextTableNumber(), currentWaiter.Id);
        var alreadyAssignedTable = CreateAssignedTable(NextTableNumber(), targetWaiter.Id);
        await SaveAsync(
            firstTable,
            alreadyAssignedTable,
            TableAssignment.Start(firstTable.Id, currentWaiter.Id, now),
            TableAssignment.Start(alreadyAssignedTable.Id, targetWaiter.Id, now));

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await AssignTablesAsync(client, managerToken, targetWaiter.Id)).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await AssignTablesAsync(
                client,
                managerToken,
                targetWaiter.Id,
                firstTable.Id,
                firstTable.Id)).StatusCode);

        var missingTableId = Guid.NewGuid();
        using (var missingResponse = await AssignTablesAsync(
            client,
            managerToken,
            targetWaiter.Id,
            firstTable.Id,
            missingTableId))
        {
            Assert.Equal(HttpStatusCode.NotFound, missingResponse.StatusCode);
            using var problem = await JsonDocument.ParseAsync(
                await missingResponse.Content.ReadAsStreamAsync());
            Assert.Equal(
                missingTableId,
                problem.RootElement.GetProperty("missingTableIds")[0].GetGuid());
        }

        using (var conflictResponse = await AssignTablesAsync(
            client,
            managerToken,
            targetWaiter.Id,
            firstTable.Id,
            alreadyAssignedTable.Id))
        {
            Assert.Equal(HttpStatusCode.Conflict, conflictResponse.StatusCode);
            using var problem = await JsonDocument.ParseAsync(
                await conflictResponse.Content.ReadAsStreamAsync());
            Assert.Contains(
                alreadyAssignedTable.Number,
                problem.RootElement.GetProperty("alreadyAssignedTableNumbers")
                    .EnumerateArray()
                    .Select(number => number.GetInt32()));
        }

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await AssignTablesAsync(client, managerToken, Guid.Empty, firstTable.Id)).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await AssignTablesAsync(client, managerToken, Guid.NewGuid(), firstTable.Id)).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await AssignTablesAsync(client, managerToken, inactiveWaiter.Id, firstTable.Id)).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await AssignTablesAsync(client, managerToken, manager.Id, firstTable.Id)).StatusCode);

        await using var verifyContext = fixture.CreateDbContext();
        Assert.Equal(
            currentWaiter.Id,
            (await verifyContext.Tables.SingleAsync(table => table.Id == firstTable.Id))
                .AssignedWaiterId);
        Assert.Equal(
            targetWaiter.Id,
            (await verifyContext.Tables.SingleAsync(table => table.Id == alreadyAssignedTable.Id))
                .AssignedWaiterId);
        Assert.Empty(await verifyContext.AuditEntries.ToArrayAsync());
        Assert.Equal(2, await verifyContext.TableAssignments.CountAsync());
    }

    [Fact]
    public async Task ManagerRoutesRequireManagerAuthentication()
    {
        await ResetApplicationDataAsync();
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiter = await CreateEmployeeAsync(factory, "Waiter", EmployeeRoles.Waiter);
        var manager = await CreateEmployeeAsync(factory, "Manager", EmployeeRoles.Manager);
        var table = Table.Create(NextTableNumber());
        await SaveAsync(table);
        var guestAccess = await GetGuestAccessAsync(client, table.PublicCode);
        var waiterToken = await LoginAsync(client, waiter);
        var managerToken = await LoginAsync(client, manager);
        var requests = new (HttpMethod Method, string Path, object? Body)[]
        {
            (HttpMethod.Get, "/api/manager/interventions", null),
            (HttpMethod.Get, "/api/manager/tables", null),
            (HttpMethod.Get, "/api/manager/waiters", null),
            (HttpMethod.Get, "/api/manager/orders", null),
            (HttpMethod.Post, "/api/manager/table-assignments",
                new { waiterId = waiter.Id, tableIds = new[] { table.Id } }),
            (HttpMethod.Post, "/api/manager/schedule/lock", null),
            (HttpMethod.Post, $"/api/manager/orders/{Guid.NewGuid():D}/resolve-intervention",
                new { note = "Reviewed." })
        };

        foreach (var request in requests)
        {
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await SendAsync(
                    client,
                    request.Method,
                    request.Path,
                    waiterToken,
                    request.Body)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                (await SendAsync(
                    client,
                    request.Method,
                    request.Path,
                    guestAccess.AccessToken,
                    request.Body)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                (await SendAsync(
                    client,
                    request.Method,
                    request.Path,
                    token: null,
                    request.Body)).StatusCode);
            using var managerResponse = await SendAsync(
                client,
                request.Method,
                request.Path,
                managerToken,
                request.Body);
            Assert.DoesNotContain(
                managerResponse.StatusCode,
                new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
            Assert.True((int)managerResponse.StatusCode < 500);
        }
    }

    [Fact]
    public async Task ScheduleLockReportsUnassignedTablesAndAllowsLaterReassignmentAndRelocking()
    {
        await ResetApplicationDataAsync();
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var firstWaiter = await CreateEmployeeAsync(factory, "First", EmployeeRoles.Waiter);
        var secondWaiter = await CreateEmployeeAsync(factory, "Second", EmployeeRoles.Waiter);
        var manager = await CreateEmployeeAsync(factory, "Manager", EmployeeRoles.Manager);
        var now = factory.Clock.GetUtcNow();
        var assignedTable = CreateAssignedTable(NextTableNumber(), firstWaiter.Id);
        var unassignedTable = Table.Create(NextTableNumber());
        var secondUnassignedTable = Table.Create(NextTableNumber());
        await SaveAsync(
            assignedTable,
            unassignedTable,
            secondUnassignedTable,
            TableAssignment.Start(assignedTable.Id, firstWaiter.Id, now));
        var managerToken = await LoginAsync(client, manager);

        using (var rejected = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/manager/schedule/lock",
            managerToken))
        {
            Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
            using var problem = await JsonDocument.ParseAsync(
                await rejected.Content.ReadAsStreamAsync());
            Assert.Contains(
                unassignedTable.Number,
                problem.RootElement.GetProperty("unassignedTableNumbers")
                    .EnumerateArray()
                    .Select(number => number.GetInt32()));
            Assert.Contains(
                secondUnassignedTable.Number,
                problem.RootElement.GetProperty("unassignedTableNumbers")
                    .EnumerateArray()
                    .Select(number => number.GetInt32()));
            Assert.Contains(
                $"Stolu br. {unassignedTable.Number} nije dodijeljen konobar",
                problem.RootElement.GetProperty("detail").GetString());
        }

        await using (var verifyContext = fixture.CreateDbContext())
        {
            Assert.Empty(await verifyContext.ScheduleLocks.ToArrayAsync());
            Assert.Empty(await verifyContext.AuditEntries.ToArrayAsync());
        }

        var assignmentResponse = await AssignTablesAsync(
            client,
            managerToken,
            secondWaiter.Id,
            unassignedTable.Id,
            secondUnassignedTable.Id);
        Assert.Equal(HttpStatusCode.OK, assignmentResponse.StatusCode);
        assignmentResponse.Dispose();

        var firstLockResponse = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/manager/schedule/lock",
            managerToken);
        Assert.Equal(HttpStatusCode.OK, firstLockResponse.StatusCode);
        var firstLock = await firstLockResponse.Content
            .ReadFromJsonAsync<ManagerScheduleLockResponse>();
        Assert.NotNull(firstLock);
        Assert.Equal(manager.Id, firstLock.LockedByManagerId);
        Assert.InRange(
            firstLock.LockedAt,
            factory.Clock.GetUtcNow().AddTicks(-10),
            factory.Clock.GetUtcNow());
        firstLockResponse.Dispose();

        var reassignResponse = await AssignTablesAsync(
            client,
            managerToken,
            secondWaiter.Id,
            assignedTable.Id);
        Assert.Equal(HttpStatusCode.OK, reassignResponse.StatusCode);
        reassignResponse.Dispose();

        var secondLockResponse = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/manager/schedule/lock",
            managerToken);
        Assert.Equal(HttpStatusCode.OK, secondLockResponse.StatusCode);
        secondLockResponse.Dispose();

        using (var tablesResponse = await SendAsync(
            client,
            HttpMethod.Get,
            "/api/manager/tables",
            managerToken))
        {
            Assert.Equal(HttpStatusCode.OK, tablesResponse.StatusCode);
            var tables = await tablesResponse.Content.ReadFromJsonAsync<ManagerTablesResponse>();
            Assert.NotNull(tables);
            Assert.NotNull(tables.LastScheduleLock);
            Assert.Equal(manager.DisplayName, tables.LastScheduleLock.LockedByDisplayName);
            Assert.InRange(
                tables.LastScheduleLock.LockedAt,
                firstLock.LockedAt.AddTicks(-10),
                firstLock.LockedAt.AddTicks(10));
        }

        await using var finalContext = fixture.CreateDbContext();
        Assert.Equal(2, await finalContext.ScheduleLocks.CountAsync());
        Assert.Equal(2, await finalContext.AuditEntries.CountAsync(entry =>
            entry.Action == AuditActions.ScheduleLocked
            && entry.ActorEmployeeId == manager.Id));
        Assert.Equal(
            secondWaiter.Id,
            (await finalContext.Tables.SingleAsync(table => table.Id == assignedTable.Id))
                .AssignedWaiterId);
    }

    [Fact]
    public async Task ManagerViewsShowAssignmentsCountsWaitersAndOrdersAcrossSessions()
    {
        await ResetApplicationDataAsync();
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiter = await CreateEmployeeAsync(factory, "Active Waiter", EmployeeRoles.Waiter);
        var manager = await CreateEmployeeAsync(
            factory,
            "Manager",
            EmployeeRoles.Manager,
            EmployeeRoles.Waiter);
        var inactiveWaiter = await CreateEmployeeAsync(
            factory,
            "Inactive Waiter",
            false,
            EmployeeRoles.Waiter);
        var now = factory.Clock.GetUtcNow();
        var assignedTable = CreateAssignedTable(NextTableNumber(), waiter.Id);
        var unassignedTable = Table.Create(NextTableNumber());
        var closedTable = CreateAssignedTable(NextTableNumber(), waiter.Id);
        var activeSession = TableSession.Open(assignedTable.Id, now);
        var unassignedSession = TableSession.Open(unassignedTable.Id, now);
        var closedSession = TableSession.Open(closedTable.Id, now);
        var incomingOrder = CreateOrder(unassignedSession.Id);
        var activeNewOrder = CreateOrder(activeSession.Id);
        var activeInProgressOrder = CreateOrder(activeSession.Id);
        activeInProgressOrder.Claim(waiter.Id);
        var pendingInterventionOrder = CreateOrder(activeSession.Id);
        pendingInterventionOrder.Claim(waiter.Id);
        pendingInterventionOrder.MarkDelivered(DeliveryOutcome.WithIssue);
        var closedOrder = CreateOrder(closedSession.Id);
        closedOrder.Claim(waiter.Id);
        closedOrder.MarkDelivered(DeliveryOutcome.WithoutIssue);
        closedSession.Close(waiter.Id, now.AddMinutes(1), [closedOrder]);
        await SaveAsync(
            assignedTable,
            unassignedTable,
            closedTable,
            TableAssignment.Start(assignedTable.Id, waiter.Id, now),
            TableAssignment.Start(closedTable.Id, waiter.Id, now),
            activeSession,
            unassignedSession,
            closedSession,
            incomingOrder,
            activeNewOrder,
            activeInProgressOrder,
            pendingInterventionOrder,
            closedOrder);
        var managerToken = await LoginAsync(client, manager);
        var waiterToken = await LoginAsync(client, waiter);

        var tablesResponse = await SendAsync(
            client,
            HttpMethod.Get,
            "/api/manager/tables",
            managerToken);
        Assert.Equal(HttpStatusCode.OK, tablesResponse.StatusCode);
        var tables = await tablesResponse.Content.ReadFromJsonAsync<ManagerTablesResponse>();
        Assert.NotNull(tables);
        Assert.Null(tables.LastScheduleLock);
        Assert.Equal(
            tables.Tables.OrderBy(table => table.Number).Select(table => table.Number),
            tables.Tables.Select(table => table.Number));
        var assignedTableResponse = Assert.Single(
            tables.Tables,
            table => table.TableId == assignedTable.Id);
        Assert.Equal(waiter.Id, assignedTableResponse.AssignedWaiterId);
        Assert.Equal("Active Waiter", assignedTableResponse.AssignedWaiterDisplayName);
        Assert.Equal(activeSession.Id, assignedTableResponse.ActiveSessionId);
        Assert.Equal(2, assignedTableResponse.UndeliveredOrderCount);
        Assert.Equal(1, assignedTableResponse.PendingInterventionCount);
        var unassignedTableResponse = Assert.Single(
            tables.Tables,
            table => table.TableId == unassignedTable.Id);
        Assert.Null(unassignedTableResponse.AssignedWaiterId);
        Assert.Null(unassignedTableResponse.AssignedWaiterDisplayName);
        Assert.Equal(unassignedSession.Id, unassignedTableResponse.ActiveSessionId);
        Assert.Equal(1, unassignedTableResponse.UndeliveredOrderCount);
        Assert.Null(Assert.Single(tables.Tables, table => table.TableId == closedTable.Id)
            .ActiveSessionId);
        tablesResponse.Dispose();

        var waitersResponse = await SendAsync(
            client,
            HttpMethod.Get,
            "/api/manager/waiters",
            managerToken);
        Assert.Equal(HttpStatusCode.OK, waitersResponse.StatusCode);
        var waiters = await waitersResponse.Content.ReadFromJsonAsync<ManagerWaiterResponse[]>();
        Assert.NotNull(waiters);
        var waiterResponse = Assert.Single(waiters);
        Assert.Equal(waiter.Id, waiterResponse.Id);
        Assert.Equal("Active Waiter", waiterResponse.DisplayName);
        Assert.Equal(2, waiterResponse.AssignedTableCount);
        Assert.Equal(
            new[] { assignedTable.Number, closedTable.Number }.Order(),
            waiterResponse.AssignedTableNumbers.Order());
        Assert.DoesNotContain(waiters, item =>
            item.Id == manager.Id || item.Id == inactiveWaiter.Id);
        waitersResponse.Dispose();

        var ordersResponse = await SendAsync(
            client,
            HttpMethod.Get,
            "/api/manager/orders",
            managerToken);
        Assert.Equal(HttpStatusCode.OK, ordersResponse.StatusCode);
        var orders = await ordersResponse.Content.ReadFromJsonAsync<ManagerOrderResponse[]>();
        Assert.NotNull(orders);
        Assert.Equal(5, orders.Length);
        Assert.Equal(orders.OrderBy(order => order.CreatedAt)
                .ThenBy(order => order.OrderId)
                .Select(order => order.OrderId),
            orders.Select(order => order.OrderId));
        Assert.Contains(orders, order =>
            order.OrderId == incomingOrder.Id
            && order.TableNumber == unassignedTable.Number
            && order.Status == "Received"
            && order.WaiterId is null);
        Assert.Contains(orders, order =>
            order.OrderId == activeInProgressOrder.Id
            && order.Status == nameof(OrderStatus.InProgress)
            && order.WaiterId == waiter.Id
            && order.WaiterDisplayName == "Active Waiter");
        Assert.Contains(orders, order =>
            order.OrderId == pendingInterventionOrder.Id
            && order.DeliveryOutcome == "issue"
            && order.InterventionStatus == nameof(InterventionStatus.Pending));
        Assert.Contains(orders, order => order.OrderId == closedOrder.Id);
        ordersResponse.Dispose();
    }

    [Fact]
    public async Task TenConcurrentReassignmentsPreserveFinalTableAndOrderResponsibility()
    {
        await ResetApplicationDataAsync();
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var originalWaiter = await CreateEmployeeAsync(factory, "Original", EmployeeRoles.Waiter);
        var firstTarget = await CreateEmployeeAsync(factory, "Target A", EmployeeRoles.Waiter);
        var secondTarget = await CreateEmployeeAsync(factory, "Target B", EmployeeRoles.Waiter);
        var manager = await CreateEmployeeAsync(factory, "Manager", EmployeeRoles.Manager);
        var managerToken = await LoginAsync(client, manager);

        for (var attempt = 0; attempt < 10; attempt++)
        {
            var now = factory.Clock.GetUtcNow();
            var table = CreateAssignedTable(NextTableNumber(), originalWaiter.Id);
            var session = TableSession.Open(table.Id, now);
            var order = CreateOrder(session.Id);
            order.Claim(originalWaiter.Id);
            await SaveAsync(
                table,
                TableAssignment.Start(table.Id, originalWaiter.Id, now),
                session,
                order);

            var gate = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var requests = new[]
            {
                AssignAfterGateAsync(
                    gate.Task,
                    client,
                    managerToken,
                    firstTarget.Id,
                    table.Id),
                AssignAfterGateAsync(
                    gate.Task,
                    client,
                    managerToken,
                    secondTarget.Id,
                    table.Id)
            };
            gate.SetResult(true);
            var responses = await Task.WhenAll(requests);
            var successful = responses
                .Where(response => response.StatusCode == HttpStatusCode.OK)
                .ToArray();
            Assert.True(
                successful.Length > 0,
                string.Join(
                    Environment.NewLine,
                    await Task.WhenAll(responses.Select(async response =>
                        $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}"))));
            Assert.DoesNotContain(responses, response => (int)response.StatusCode >= 500);
            Assert.All(responses, response =>
                Assert.Contains(
                    response.StatusCode,
                    new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
            foreach (var response in responses)
            {
                response.Dispose();
            }

            await using var verifyContext = fixture.CreateDbContext();
            var finalWaiterId = (await verifyContext.Tables
                .SingleAsync(candidate => candidate.Id == table.Id)).AssignedWaiterId;
            Assert.Contains(finalWaiterId, new Guid?[] { firstTarget.Id, secondTarget.Id });
            Assert.Equal(
                finalWaiterId,
                (await verifyContext.Orders.SingleAsync(candidate => candidate.Id == order.Id))
                    .ClaimedByWaiterId);
            Assert.Equal(successful.Length, await verifyContext.AuditEntries.CountAsync(entry =>
                entry.TableId == table.Id
                && entry.Action == AuditActions.TableReassigned));
            Assert.Equal(successful.Length, await verifyContext.AuditEntries.CountAsync(entry =>
                entry.EntityId == order.Id
                && entry.Action == AuditActions.OrderResponsibilityTransferred));
        }
    }

    private GuestApiFactory CreateFactory()
    {
        return new GuestApiFactory(fixture.ConnectionString);
    }

    private async Task ResetApplicationDataAsync()
    {
        await using var dbContext = fixture.CreateDbContext();
        await dbContext.Database.ExecuteSqlRawAsync(
            """
            TRUNCATE TABLE
                "TableAssignments",
                "ScheduleLocks",
                "AuditEntries",
                "OrderItems",
                "Orders",
                "TableSessions",
                "Tables",
                "Drinks",
                "AspNetUsers"
            CASCADE;
            """);
    }

    private async Task<Employee> CreateEmployeeAsync(
        GuestApiFactory factory,
        string displayName,
        params string[] roles)
    {
        return await CreateEmployeeAsync(factory, displayName, true, roles);
    }

    private async Task<Employee> CreateEmployeeAsync(
        GuestApiFactory factory,
        string displayName,
        bool isActive,
        params string[] roles)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Employee>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var role in roles)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                var roleResult = await roleManager.CreateAsync(new IdentityRole<Guid>(role));
                Assert.True(roleResult.Succeeded);
            }
        }

        var userName = $"c4-{Guid.NewGuid():N}@bsms.local";
        var employee = new Employee
        {
            UserName = userName,
            Email = userName,
            EmailConfirmed = true,
            LockoutEnabled = true,
            DisplayName = displayName,
            IsActive = isActive
        };
        var createResult = await userManager.CreateAsync(employee, Password);
        Assert.True(
            createResult.Succeeded,
            string.Join("; ", createResult.Errors.Select(error => error.Description)));
        foreach (var role in roles)
        {
            var assignment = await userManager.AddToRoleAsync(employee, role);
            Assert.True(
                assignment.Succeeded,
                string.Join("; ", assignment.Errors.Select(error => error.Description)));
        }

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
        string token,
        Guid waiterId,
        Guid tableId)
    {
        return SendAfterGateAsync(
            gate,
            () => AssignTablesAsync(client, token, waiterId, tableId));
    }

    private static async Task<HttpResponseMessage> SendAfterGateAsync(
        Task<bool> gate,
        Func<Task<HttpResponseMessage>> send)
    {
        await gate;
        return await send();
    }

    private static Task<WaiterOrdersResponse> GetWaiterOrdersAsync(
        HttpClient client,
        string token)
    {
        return GetAsync<WaiterOrdersResponse>(client, "/api/waiter/orders", token);
    }

    private static async Task<T> GetAsync<T>(
        HttpClient client,
        string path,
        string token)
    {
        using var response = await SendAsync(client, HttpMethod.Get, path, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<T>();
        Assert.NotNull(result);
        return result;
    }

    private static async Task<GuestAccessResponse> GetGuestAccessAsync(
        HttpClient client,
        Guid publicCode)
    {
        var response = await client.PostAsJsonAsync(
            "/api/guest/access",
            new { tableCode = publicCode.ToString("D") });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var access = await response.Content.ReadFromJsonAsync<GuestAccessResponse>();
        Assert.NotNull(access);
        return access;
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
        return Random.Shared.Next(200_000, int.MaxValue);
    }
}
