using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BeverageService.Api.Models;
using BeverageService.Api.Services;
using BeverageService.Domain;
using BeverageService.Infrastructure.Auditing;
using BeverageService.Infrastructure.Identity;
using BeverageService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeverageService.Infrastructure.IntegrationTests;

[Collection(PostgreSqlCollection.Name)]
public sealed class WaiterApiTests(PostgreSqlFixture fixture)
{
    private const string Password = "Waiter!Passw0rd";

    [Fact]
    public async Task OrdersAreScopedAndWaiterEndpointsRequireWaiterAuthentication()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiterA = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var waiterB = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var manager = await CreateEmployeeAsync(factory, EmployeeRoles.Manager);
        var tableA = CreateAssignedTable(NextTableNumber(), waiterA.Id);
        var tableB = CreateAssignedTable(NextTableNumber(), waiterB.Id);
        var sessionA = TableSession.Open(tableA.Id, factory.Clock.GetUtcNow());
        var sessionB = TableSession.Open(tableB.Id, factory.Clock.GetUtcNow());
        var incomingA = CreateOrder(sessionA.Id);
        var incomingB = CreateOrder(sessionB.Id);
        var inProgressA = CreateOrder(sessionA.Id);
        inProgressA.Claim(waiterA.Id);
        var inProgressB = CreateOrder(sessionB.Id);
        inProgressB.Claim(waiterB.Id);
        await SaveAsync(tableA, tableB, sessionA, sessionB, incomingA, incomingB, inProgressA, inProgressB);

        var waiterToken = await LoginAsync(client, waiterA);
        var managerToken = await LoginAsync(client, manager);
        var waiterOrdersResponse = await SendAsync(
            client,
            HttpMethod.Get,
            "/api/waiter/orders",
            waiterToken);

        Assert.Equal(HttpStatusCode.OK, waiterOrdersResponse.StatusCode);
        var waiterOrders = await waiterOrdersResponse.Content.ReadFromJsonAsync<WaiterOrdersResponse>();
        Assert.NotNull(waiterOrders);
        var incoming = Assert.Single(waiterOrders.Incoming);
        Assert.Equal(incomingA.Id, incoming.OrderId);
        Assert.Equal("Received", incoming.Status);
        var inProgress = Assert.Single(waiterOrders.InProgress);
        Assert.Equal(inProgressA.Id, inProgress.OrderId);
        Assert.DoesNotContain(waiterOrders.Incoming, order => order.OrderId == incomingB.Id);
        Assert.DoesNotContain(waiterOrders.InProgress, order => order.OrderId == inProgressB.Id);

        var managerResponse = await SendAsync(
            client,
            HttpMethod.Get,
            "/api/waiter/orders",
            managerToken);
        Assert.Equal(HttpStatusCode.Forbidden, managerResponse.StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await SendAsync(
                client,
                HttpMethod.Get,
                "/api/waiter/tables",
                managerToken)).StatusCode);

        var guestAccessResponse = await client.PostAsJsonAsync(
            "/api/guest/access",
            new { tableCode = tableA.PublicCode.ToString("D") });
        var guestAccess = await guestAccessResponse.Content.ReadFromJsonAsync<GuestAccessResponse>();
        Assert.NotNull(guestAccess);
        foreach (var route in new[] { "/api/waiter/orders", "/api/waiter/tables" })
        {
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                (await SendAsync(client, HttpMethod.Get, route, token: null)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                (await SendAsync(client, HttpMethod.Get, route, guestAccess.AccessToken)).StatusCode);
        }
    }

    [Fact]
    public async Task TablesShowOnlyAssignmentsAndCurrentSessionCounts()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiterA = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var waiterB = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var occupiedTable = CreateAssignedTable(NextTableNumber(), waiterA.Id);
        var freeTable = CreateAssignedTable(NextTableNumber(), waiterA.Id);
        var otherWaiterTable = CreateAssignedTable(NextTableNumber(), waiterB.Id);
        var session = TableSession.Open(occupiedTable.Id, factory.Clock.GetUtcNow());
        var undeliveredOrder = CreateOrder(session.Id);
        var pendingIntervention = CreateOrder(session.Id);
        pendingIntervention.Claim(waiterA.Id);
        pendingIntervention.MarkDelivered(DeliveryOutcome.WithIssue);
        await SaveAsync(
            occupiedTable,
            freeTable,
            otherWaiterTable,
            session,
            undeliveredOrder,
            pendingIntervention);

        var response = await SendAsync(
            client,
            HttpMethod.Get,
            "/api/waiter/tables",
            await LoginAsync(client, waiterA));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tables = await response.Content.ReadFromJsonAsync<WaiterTableResponse[]>();
        Assert.NotNull(tables);
        Assert.Equal(2, tables.Length);
        Assert.DoesNotContain(tables, table => table.TableId == otherWaiterTable.Id);

        var occupied = Assert.Single(tables, table => table.TableId == occupiedTable.Id);
        Assert.Equal(session.Id, occupied.ActiveSessionId);
        Assert.Equal(
            session.OpenedAt.AddTicks(-(session.OpenedAt.Ticks % 10)),
            occupied.SessionOpenedAt);
        Assert.Equal(1, occupied.UndeliveredOrderCount);
        Assert.Equal(1, occupied.PendingInterventionCount);

        var free = Assert.Single(tables, table => table.TableId == freeTable.Id);
        Assert.Null(free.ActiveSessionId);
        Assert.Null(free.SessionOpenedAt);
        Assert.Equal(0, free.UndeliveredOrderCount);
        Assert.Equal(0, free.PendingInterventionCount);
    }

    [Fact]
    public async Task TakingOrdersEnforcesOwnershipAndDomainTransitionsAndWritesAudit()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiterA = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var waiterB = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var tableA = CreateAssignedTable(NextTableNumber(), waiterA.Id);
        var tableB = CreateAssignedTable(NextTableNumber(), waiterB.Id);
        var sessionA = TableSession.Open(tableA.Id, factory.Clock.GetUtcNow());
        var sessionB = TableSession.Open(tableB.Id, factory.Clock.GetUtcNow());
        var availableOrder = CreateOrder(sessionA.Id);
        var otherWaiterOrder = CreateOrder(sessionB.Id);
        var alreadyTakenOrder = CreateOrder(sessionA.Id);
        alreadyTakenOrder.Claim(waiterA.Id);
        var deliveredOrder = CreateOrder(sessionA.Id);
        deliveredOrder.Claim(waiterA.Id);
        deliveredOrder.MarkDelivered(DeliveryOutcome.WithoutIssue);
        await SaveAsync(
            tableA,
            tableB,
            sessionA,
            sessionB,
            availableOrder,
            otherWaiterOrder,
            alreadyTakenOrder,
            deliveredOrder);

        var waiterToken = await LoginAsync(client, waiterA);
        var takeResponse = await TakeAsync(client, availableOrder.Id, waiterToken);
        Assert.Equal(HttpStatusCode.OK, takeResponse.StatusCode);
        var taken = await takeResponse.Content.ReadFromJsonAsync<WaiterOrderActionResponse>();
        Assert.NotNull(taken);
        Assert.Equal("InProgress", taken.Status);
        Assert.Equal(waiterA.Id, taken.TakenByEmployeeId);
        Assert.NotNull(taken.TakenAt);

        await using (var dbContext = fixture.CreateDbContext())
        {
            var savedOrder = await dbContext.Orders.SingleAsync(order => order.Id == availableOrder.Id);
            Assert.Equal(OrderStatus.InProgress, savedOrder.Status);
            Assert.Equal(waiterA.Id, savedOrder.ClaimedByWaiterId);
            var audit = await dbContext.AuditEntries.SingleAsync(entry =>
                entry.EntityId == availableOrder.Id
                && entry.Action == AuditActions.OrderTaken);
            Assert.Equal(waiterA.Id, audit.ActorEmployeeId);
            Assert.Equal(tableA.Id, audit.TableId);
        }

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await TakeAsync(client, otherWaiterOrder.Id, waiterToken)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await TakeAsync(client, alreadyTakenOrder.Id, waiterToken)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await TakeAsync(client, deliveredOrder.Id, waiterToken)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await TakeAsync(client, Guid.NewGuid(), waiterToken)).StatusCode);
    }

    [Fact]
    public async Task ConcurrentTakeRequestsReturnOneSuccessAndOneConflictWithOneAuditEntry()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiter = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var table = CreateAssignedTable(NextTableNumber(), waiter.Id);
        var session = TableSession.Open(table.Id, factory.Clock.GetUtcNow());
        var order = CreateOrder(session.Id);
        await SaveAsync(table, session, order);
        var token = await LoginAsync(client, waiter);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var requests = new[]
        {
            SendAfterGateAsync(gate.Task, client, order.Id, token),
            SendAfterGateAsync(gate.Task, client, order.Id, token)
        };
        gate.SetResult();
        var responses = await Task.WhenAll(requests);

        Assert.Equal(
            1,
            responses.Count(response => response.StatusCode == HttpStatusCode.OK));
        Assert.Equal(
            1,
            responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
        Assert.DoesNotContain(responses, response => (int)response.StatusCode >= 500);
        await using var verifyContext = fixture.CreateDbContext();
        Assert.Equal(1, await verifyContext.AuditEntries.CountAsync(entry =>
            entry.EntityId == order.Id && entry.Action == AuditActions.OrderTaken));
    }

    [Theory]
    [InlineData("ok", DeliveryOutcome.WithoutIssue, InterventionStatus.NotRequired, 1)]
    [InlineData("issue", DeliveryOutcome.WithIssue, InterventionStatus.Pending, 1)]
    public async Task DeliveryPersistsOutcomeAndCorrespondingAudit(
        string outcome,
        DeliveryOutcome expectedOutcome,
        InterventionStatus expectedIntervention,
        int expectedAuditCount)
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiter = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var table = CreateAssignedTable(NextTableNumber(), waiter.Id);
        var session = TableSession.Open(table.Id, factory.Clock.GetUtcNow());
        var order = CreateOrder(session.Id);
        order.Claim(waiter.Id);
        await SaveAsync(table, session, order);
        var token = await LoginAsync(client, waiter);

        var delivery = await DeliverAsync(client, order.Id, token, outcome);

        Assert.Equal(HttpStatusCode.OK, delivery.StatusCode);
        var result = await delivery.Content.ReadFromJsonAsync<WaiterOrderActionResponse>();
        Assert.NotNull(result);
        Assert.Equal("Delivered", result.Status);
        Assert.Equal(outcome, result.Outcome);

        await using var dbContext = fixture.CreateDbContext();
        var savedOrder = await dbContext.Orders.SingleAsync(item => item.Id == order.Id);
        Assert.Equal(OrderStatus.Delivered, savedOrder.Status);
        Assert.Equal(expectedOutcome, savedOrder.DeliveryOutcome);
        Assert.Equal(expectedIntervention, savedOrder.InterventionStatus);
        Assert.Equal(expectedAuditCount, await dbContext.AuditEntries.CountAsync(entry =>
            entry.EntityId == order.Id
            && entry.Action == AuditActions.OrderDelivered));
        Assert.Equal(
            outcome == "issue" ? 1 : 0,
            await dbContext.AuditEntries.CountAsync(entry =>
                entry.EntityId == order.Id
                && entry.Action == AuditActions.InterventionRequested));

        var waiterOrders = await SendAsync(client, HttpMethod.Get, "/api/waiter/orders", token);
        var orderLists = await waiterOrders.Content.ReadFromJsonAsync<WaiterOrdersResponse>();
        Assert.NotNull(orderLists);
        Assert.DoesNotContain(orderLists.InProgress, item => item.OrderId == order.Id);
    }

    [Fact]
    public async Task DeliveryRequiresTheClaimingWaiterAndRejectsUntakenOrdersAndUnknownOutcome()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiterA = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var waiterB = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var tableA = CreateAssignedTable(NextTableNumber(), waiterA.Id);
        var tableB = CreateAssignedTable(NextTableNumber(), waiterB.Id);
        var sessionA = TableSession.Open(tableA.Id, factory.Clock.GetUtcNow());
        var sessionB = TableSession.Open(tableB.Id, factory.Clock.GetUtcNow());
        var untakenOrder = CreateOrder(sessionA.Id);
        var otherWaiterOrder = CreateOrder(sessionB.Id);
        otherWaiterOrder.Claim(waiterB.Id);
        await SaveAsync(tableA, tableB, sessionA, sessionB, untakenOrder, otherWaiterOrder);
        var tokenA = await LoginAsync(client, waiterA);

        Assert.Equal(
            HttpStatusCode.Conflict,
            (await DeliverAsync(client, untakenOrder.Id, tokenA, "ok")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await DeliverAsync(client, otherWaiterOrder.Id, tokenA, "ok")).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await DeliverAsync(client, untakenOrder.Id, tokenA, "cancel")).StatusCode);
    }

    [Fact]
    public async Task DevelopmentSeederAssignsTenTablesFourThreeThreeAndIsIdempotent()
    {
        using var factory = CreateFactory();
        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<BsmsDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Employee>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var waiters = new[]
        {
            await FindOrCreateNamedWaiterAsync(userManager, roleManager, "waiter1@bsms.local"),
            await FindOrCreateNamedWaiterAsync(userManager, roleManager, "waiter2@bsms.local"),
            await FindOrCreateNamedWaiterAsync(userManager, roleManager, "waiter3@bsms.local")
        };

        for (var number = 1; number <= 10; number++)
        {
            if (!await dbContext.Tables.AnyAsync(table => table.Number == number))
            {
                dbContext.Tables.Add(Table.Create(number));
            }
        }

        await dbContext.SaveChangesAsync();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Seed:DefaultPassword"] = Password
            })
            .Build();
        await DevelopmentDataSeeder.SeedAsync(
            dbContext,
            userManager,
            roleManager,
            configuration,
            NullLogger<BsmsDbContext>.Instance);
        await DevelopmentDataSeeder.SeedAsync(
            dbContext,
            userManager,
            roleManager,
            configuration,
            NullLogger<BsmsDbContext>.Instance);

        var tables = await dbContext.Tables
            .Where(table => table.Number >= 1 && table.Number <= 10)
            .OrderBy(table => table.Number)
            .ToArrayAsync();
        Assert.Equal(10, tables.Length);
        Assert.Equal(4, tables.Count(table => table.AssignedWaiterId == waiters[0].Id));
        Assert.Equal(3, tables.Count(table => table.AssignedWaiterId == waiters[1].Id));
        Assert.Equal(3, tables.Count(table => table.AssignedWaiterId == waiters[2].Id));
    }

    private GuestApiFactory CreateFactory()
    {
        return new GuestApiFactory(fixture.ConnectionString);
    }

    private async Task<Employee> CreateEmployeeAsync(GuestApiFactory factory, string role)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Employee>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var userName = $"waiter-{Guid.NewGuid():N}@bsms.local";
        var employee = new Employee
        {
            UserName = userName,
            Email = userName,
            EmailConfirmed = true,
            LockoutEnabled = true,
            DisplayName = userName,
            IsActive = true
        };
        var created = await userManager.CreateAsync(employee, Password);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));
        if (!await roleManager.RoleExistsAsync(role))
        {
            var roleCreated = await roleManager.CreateAsync(new IdentityRole<Guid>(role));
            Assert.True(roleCreated.Succeeded);
        }

        var assigned = await userManager.AddToRoleAsync(employee, role);
        Assert.True(assigned.Succeeded, string.Join("; ", assigned.Errors.Select(error => error.Description)));
        return employee;
    }

    private static async Task<Employee> FindOrCreateNamedWaiterAsync(
        UserManager<Employee> userManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        string userName)
    {
        var employee = await userManager.FindByNameAsync(userName);
        if (employee is null)
        {
            employee = new Employee
            {
                UserName = userName,
                Email = userName,
                EmailConfirmed = true,
                LockoutEnabled = true,
                DisplayName = userName
            };
            var createResult = await userManager.CreateAsync(employee, Password);
            Assert.True(
                createResult.Succeeded,
                string.Join("; ", createResult.Errors.Select(error => error.Description)));
        }

        if (!await roleManager.RoleExistsAsync(EmployeeRoles.Waiter))
        {
            var roleResult = await roleManager.CreateAsync(
                new IdentityRole<Guid>(EmployeeRoles.Waiter));
            Assert.True(roleResult.Succeeded);
        }

        if (!await userManager.IsInRoleAsync(employee, EmployeeRoles.Waiter))
        {
            var assignment = await userManager.AddToRoleAsync(employee, EmployeeRoles.Waiter);
            Assert.True(assignment.Succeeded);
        }

        return employee;
    }

    private static async Task<string> LoginAsync(HttpClient client, Employee employee)
    {
        var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new { userName = employee.UserName, password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = await response.Content.ReadFromJsonAsync<EmployeeLoginResponse>();
        Assert.NotNull(login);
        return login.AccessToken;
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

    private static Task<HttpResponseMessage> DeliverAsync(
        HttpClient client,
        Guid orderId,
        string token,
        string outcome)
    {
        return SendAsync(
            client,
            HttpMethod.Post,
            $"/api/waiter/orders/{orderId:D}/deliver",
            token,
            new { outcome });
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

    private static async Task<HttpResponseMessage> SendAfterGateAsync(
        Task gate,
        HttpClient client,
        Guid orderId,
        string token)
    {
        await gate;
        return await TakeAsync(client, orderId, token);
    }

    private async Task SaveAsync(params object[] entities)
    {
        await using var dbContext = fixture.CreateDbContext();
        dbContext.AddRange(entities);
        await dbContext.SaveChangesAsync();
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
        return Random.Shared.Next(1_000, int.MaxValue);
    }
}
