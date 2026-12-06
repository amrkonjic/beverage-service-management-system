using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BeverageService.Api.Models;
using BeverageService.Api.Services;
using BeverageService.Domain;
using BeverageService.Infrastructure.Identity;
using BeverageService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BeverageService.Infrastructure.IntegrationTests;

[Collection(PostgreSqlCollection.Name)]
public sealed class StaffHubApiTests(PostgreSqlFixture fixture)
{
    private const string Password = "StaffHub!Passw0rd";
    private static readonly TimeSpan NotificationTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan NoNotificationWindow = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task HubRejectsMissingAndGuestTokensAndAcceptsStaffToken()
    {
        await ResetApplicationDataAsync();
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var table = Table.Create(NextTableNumber());
        await SaveAsync(table);
        var waiter = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var waiterToken = await LoginAsync(client, waiter);
        var guestToken = (await GetGuestAccessAsync(client, table.PublicCode)).AccessToken;

        await using var missingTokenConnection = BuildConnection(factory, token: null);
        await Assert.ThrowsAnyAsync<Exception>(
            () => missingTokenConnection.StartAsync().WaitAsync(NotificationTimeout));

        await using var guestConnection = BuildConnection(factory, guestToken);
        await Assert.ThrowsAnyAsync<Exception>(
            () => guestConnection.StartAsync().WaitAsync(NotificationTimeout));

        await using var staffConnection = await StartConnectionAsync(factory, waiterToken);
    }

    [Fact]
    public async Task NewGuestOrdersNotifyTheAssignedWaiterAndManagerOnlyAfterSaving()
    {
        await ResetApplicationDataAsync();
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiterOne = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var waiterTwo = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var manager = await CreateEmployeeAsync(factory, EmployeeRoles.Manager);
        var assignedTable = CreateAssignedTable(NextTableNumber(), waiterOne.Id);
        var unassignedTable = Table.Create(NextTableNumber());
        var drink = Drink.Create("Water", 2m);
        await SaveAsync(
            assignedTable,
            unassignedTable,
            drink,
            TableAssignment.Start(
                assignedTable.Id,
                waiterOne.Id,
                factory.Clock.GetUtcNow()));

        await using var waiterOneConnection = await StartConnectionAsync(
            factory,
            await LoginAsync(client, waiterOne));
        await using var waiterTwoConnection = await StartConnectionAsync(
            factory,
            await LoginAsync(client, waiterTwo));
        await using var managerConnection = await StartConnectionAsync(
            factory,
            await LoginAsync(client, manager));

        var assignedWaiterNotice = Listen(waiterOneConnection);
        var otherWaiterNotice = Listen(waiterTwoConnection);
        var managerNotice = Listen(managerConnection);
        const string idempotencyKey = "C6000000-0000-0000-0000-000000000001";
        var guestAccess = await GetGuestAccessAsync(client, assignedTable.PublicCode);
        using var firstOrderResponse = await PostGuestOrderAsync(
            client,
            guestAccess.AccessToken,
            idempotencyKey,
            drink.Id);
        Assert.Equal(HttpStatusCode.Created, firstOrderResponse.StatusCode);

        var order = await firstOrderResponse.Content.ReadFromJsonAsync<GuestOrderResponse>();
        Assert.NotNull(order);
        Assert.Equal("orderSubmitted", GetNotificationType(await assignedWaiterNotice.ReceiveAsync()));
        Assert.Equal("orderSubmitted", GetNotificationType(await managerNotice.ReceiveAsync()));
        await AssertNoNotificationAsync(otherWaiterNotice);

        using (var request = new HttpRequestMessage(HttpMethod.Get, "/api/waiter/orders"))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                await LoginAsync(client, waiterOne));
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var orders = await response.Content.ReadFromJsonAsync<WaiterOrdersResponse>();
            Assert.NotNull(orders);
            Assert.Contains(orders.Incoming, incoming => incoming.OrderId == order.OrderId);
        }

        assignedWaiterNotice.Dispose();
        otherWaiterNotice.Dispose();
        managerNotice.Dispose();

        var repeatedWaiterNotice = Listen(waiterOneConnection);
        var repeatedOtherWaiterNotice = Listen(waiterTwoConnection);
        var repeatedManagerNotice = Listen(managerConnection);
        using var repeatedResponse = await PostGuestOrderAsync(
            client,
            guestAccess.AccessToken,
            idempotencyKey,
            drink.Id);
        Assert.Equal(HttpStatusCode.OK, repeatedResponse.StatusCode);
        await AssertNoNotificationAsync(repeatedWaiterNotice);
        await AssertNoNotificationAsync(repeatedOtherWaiterNotice);
        await AssertNoNotificationAsync(repeatedManagerNotice);

        repeatedWaiterNotice.Dispose();
        repeatedOtherWaiterNotice.Dispose();
        repeatedManagerNotice.Dispose();

        var unassignedWaiterNotice = Listen(waiterOneConnection);
        var unassignedOtherWaiterNotice = Listen(waiterTwoConnection);
        var unassignedManagerNotice = Listen(managerConnection);
        var unassignedAccess = await GetGuestAccessAsync(client, unassignedTable.PublicCode);
        using var unassignedResponse = await PostGuestOrderAsync(
            client,
            unassignedAccess.AccessToken,
            "C6000000-0000-0000-0000-000000000002",
            drink.Id);
        Assert.Equal(HttpStatusCode.Created, unassignedResponse.StatusCode);
        Assert.Equal("orderSubmitted", GetNotificationType(await unassignedManagerNotice.ReceiveAsync()));
        await AssertNoNotificationAsync(unassignedWaiterNotice);
        await AssertNoNotificationAsync(unassignedOtherWaiterNotice);
    }

    [Fact]
    public async Task TakingOrderNotifiesAssignedWaiterAndManagerButConflictDoesNotNotifyAnyone()
    {
        await ResetApplicationDataAsync();
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiterOne = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var waiterTwo = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var manager = await CreateEmployeeAsync(factory, EmployeeRoles.Manager);
        var table = CreateAssignedTable(NextTableNumber(), waiterOne.Id);
        var session = TableSession.Open(table.Id, factory.Clock.GetUtcNow());
        var availableOrder = CreateOrder(session.Id);
        var alreadyTakenOrder = CreateOrder(session.Id);
        alreadyTakenOrder.Claim(waiterOne.Id);
        await SaveAsync(
            table,
            TableAssignment.Start(table.Id, waiterOne.Id, factory.Clock.GetUtcNow()),
            session,
            availableOrder,
            alreadyTakenOrder);

        await using var waiterOneConnection = await StartConnectionAsync(
            factory,
            await LoginAsync(client, waiterOne));
        await using var waiterTwoConnection = await StartConnectionAsync(
            factory,
            await LoginAsync(client, waiterTwo));
        await using var managerConnection = await StartConnectionAsync(
            factory,
            await LoginAsync(client, manager));

        var waiterNotice = Listen(waiterOneConnection);
        var otherWaiterNotice = Listen(waiterTwoConnection);
        var managerNotice = Listen(managerConnection);
        using var takeResponse = await SendAsync(
            client,
            HttpMethod.Post,
            $"/api/waiter/orders/{availableOrder.Id:D}/take",
            await LoginAsync(client, waiterOne));
        Assert.Equal(HttpStatusCode.OK, takeResponse.StatusCode);
        Assert.Equal("changed", GetNotificationType(await waiterNotice.ReceiveAsync()));
        Assert.Equal("changed", GetNotificationType(await managerNotice.ReceiveAsync()));
        await AssertNoNotificationAsync(otherWaiterNotice);

        waiterNotice.Dispose();
        otherWaiterNotice.Dispose();
        managerNotice.Dispose();

        var failedWaiterNotice = Listen(waiterOneConnection);
        var failedOtherWaiterNotice = Listen(waiterTwoConnection);
        var failedManagerNotice = Listen(managerConnection);
        using var conflictResponse = await SendAsync(
            client,
            HttpMethod.Post,
            $"/api/waiter/orders/{alreadyTakenOrder.Id:D}/take",
            await LoginAsync(client, waiterOne));
        Assert.Equal(HttpStatusCode.Conflict, conflictResponse.StatusCode);
        await AssertNoNotificationAsync(failedWaiterNotice);
        await AssertNoNotificationAsync(failedOtherWaiterNotice);
        await AssertNoNotificationAsync(failedManagerNotice);
    }

    [Fact]
    public async Task ReassignmentNotifiesOldAndNewWaitersAndScheduleLockNotifiesManagersOnly()
    {
        await ResetApplicationDataAsync();
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiterA = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var waiterB = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var waiterC = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var manager = await CreateEmployeeAsync(factory, EmployeeRoles.Manager);
        var table = CreateAssignedTable(NextTableNumber(), waiterA.Id);
        await SaveAsync(
            table,
            TableAssignment.Start(table.Id, waiterA.Id, factory.Clock.GetUtcNow()));
        var managerToken = await LoginAsync(client, manager);

        await using var waiterAConnection = await StartConnectionAsync(
            factory,
            await LoginAsync(client, waiterA));
        await using var waiterBConnection = await StartConnectionAsync(
            factory,
            await LoginAsync(client, waiterB));
        await using var waiterCConnection = await StartConnectionAsync(
            factory,
            await LoginAsync(client, waiterC));
        await using var managerConnection = await StartConnectionAsync(factory, managerToken);

        var waiterANotice = Listen(waiterAConnection);
        var waiterBNotice = Listen(waiterBConnection);
        var waiterCNotice = Listen(waiterCConnection);
        var managerNotice = Listen(managerConnection);
        using var assignmentResponse = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/manager/table-assignments",
            managerToken,
            new ManagerTableAssignmentRequest(waiterB.Id, [table.Id]));
        Assert.Equal(HttpStatusCode.OK, assignmentResponse.StatusCode);
        Assert.Equal("changed", GetNotificationType(await waiterANotice.ReceiveAsync()));
        Assert.Equal("changed", GetNotificationType(await waiterBNotice.ReceiveAsync()));
        Assert.Equal("changed", GetNotificationType(await managerNotice.ReceiveAsync()));
        await AssertNoNotificationAsync(waiterCNotice);

        waiterANotice.Dispose();
        waiterBNotice.Dispose();
        waiterCNotice.Dispose();
        managerNotice.Dispose();

        var lockedWaiterBNotice = Listen(waiterBConnection);
        var lockedWaiterCNotice = Listen(waiterCConnection);
        var lockedManagerNotice = Listen(managerConnection);
        using var lockResponse = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/manager/schedule/lock",
            managerToken);
        Assert.Equal(HttpStatusCode.OK, lockResponse.StatusCode);
        Assert.Equal("changed", GetNotificationType(await lockedManagerNotice.ReceiveAsync()));
        await AssertNoNotificationAsync(lockedWaiterBNotice);
        await AssertNoNotificationAsync(lockedWaiterCNotice);
    }

    [Fact]
    public async Task DeliveryInterventionResolutionAndSessionCloseNotifyAssignedWaiterAndManager()
    {
        await ResetApplicationDataAsync();
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiter = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var otherWaiter = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter);
        var manager = await CreateEmployeeAsync(factory, EmployeeRoles.Manager);
        var table = CreateAssignedTable(NextTableNumber(), waiter.Id);
        var session = TableSession.Open(table.Id, factory.Clock.GetUtcNow());
        var order = CreateOrder(session.Id);
        order.Claim(waiter.Id);
        await SaveAsync(
            table,
            TableAssignment.Start(table.Id, waiter.Id, factory.Clock.GetUtcNow()),
            session,
            order);
        var waiterToken = await LoginAsync(client, waiter);
        var managerToken = await LoginAsync(client, manager);

        await using var waiterConnection = await StartConnectionAsync(factory, waiterToken);
        await using var otherWaiterConnection = await StartConnectionAsync(
            factory,
            await LoginAsync(client, otherWaiter));
        await using var managerConnection = await StartConnectionAsync(factory, managerToken);

        var deliveryWaiterNotice = Listen(waiterConnection);
        var deliveryOtherWaiterNotice = Listen(otherWaiterConnection);
        var deliveryManagerNotice = Listen(managerConnection);
        using var deliveryResponse = await SendAsync(
            client,
            HttpMethod.Post,
            $"/api/waiter/orders/{order.Id:D}/deliver",
            waiterToken,
            new { outcome = "issue" });
        Assert.Equal(HttpStatusCode.OK, deliveryResponse.StatusCode);
        Assert.Equal("changed", GetNotificationType(await deliveryWaiterNotice.ReceiveAsync()));
        Assert.Equal("changed", GetNotificationType(await deliveryManagerNotice.ReceiveAsync()));
        await AssertNoNotificationAsync(deliveryOtherWaiterNotice);

        deliveryWaiterNotice.Dispose();
        deliveryOtherWaiterNotice.Dispose();
        deliveryManagerNotice.Dispose();

        var resolutionWaiterNotice = Listen(waiterConnection);
        var resolutionOtherWaiterNotice = Listen(otherWaiterConnection);
        var resolutionManagerNotice = Listen(managerConnection);
        using var resolutionResponse = await SendAsync(
            client,
            HttpMethod.Post,
            $"/api/manager/orders/{order.Id:D}/resolve-intervention",
            managerToken,
            new { note = "Reviewed and resolved." });
        Assert.Equal(HttpStatusCode.OK, resolutionResponse.StatusCode);
        Assert.Equal("changed", GetNotificationType(await resolutionWaiterNotice.ReceiveAsync()));
        Assert.Equal("changed", GetNotificationType(await resolutionManagerNotice.ReceiveAsync()));
        await AssertNoNotificationAsync(resolutionOtherWaiterNotice);

        resolutionWaiterNotice.Dispose();
        resolutionOtherWaiterNotice.Dispose();
        resolutionManagerNotice.Dispose();

        var closeWaiterNotice = Listen(waiterConnection);
        var closeOtherWaiterNotice = Listen(otherWaiterConnection);
        var closeManagerNotice = Listen(managerConnection);
        using var closeResponse = await SendAsync(
            client,
            HttpMethod.Post,
            $"/api/sessions/{session.Id:D}/close",
            waiterToken);
        Assert.Equal(HttpStatusCode.OK, closeResponse.StatusCode);
        Assert.Equal("changed", GetNotificationType(await closeWaiterNotice.ReceiveAsync()));
        Assert.Equal("changed", GetNotificationType(await closeManagerNotice.ReceiveAsync()));
        await AssertNoNotificationAsync(closeOtherWaiterNotice);
    }

    [Fact]
    public async Task ThrowingNotifierDoesNotChangeGuestOrderResponseOrPersistence()
    {
        await ResetApplicationDataAsync();
        using var factory = CreateFactory(services =>
        {
            services.RemoveAll<IStaffNotifier>();
            services.AddScoped<IStaffNotifier, ThrowingStaffNotifier>();
        });
        using var client = factory.CreateClient();
        var table = Table.Create(NextTableNumber());
        var drink = Drink.Create("Water", 2m);
        await SaveAsync(table, drink);
        var guestAccess = await GetGuestAccessAsync(client, table.PublicCode);

        using var response = await PostGuestOrderAsync(
            client,
            guestAccess.AccessToken,
            "C6000000-0000-0000-0000-000000000003",
            drink.Id);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await using var dbContext = fixture.CreateDbContext();
        Assert.Equal(1, await dbContext.Orders.CountAsync());
    }

    private GuestApiFactory CreateFactory(Action<IServiceCollection>? configureTestServices = null)
    {
        return new GuestApiFactory(
            fixture.ConnectionString,
            configureTestServices: configureTestServices);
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
        string role)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Employee>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        if (!await roleManager.RoleExistsAsync(role))
        {
            var result = await roleManager.CreateAsync(new IdentityRole<Guid>(role));
            Assert.True(result.Succeeded);
        }

        var userName = $"staff-hub-{Guid.NewGuid():N}@bsms.local";
        var employee = new Employee
        {
            UserName = userName,
            Email = userName,
            EmailConfirmed = true,
            LockoutEnabled = true,
            DisplayName = userName,
            IsActive = true
        };
        var createResult = await userManager.CreateAsync(employee, Password);
        Assert.True(
            createResult.Succeeded,
            string.Join("; ", createResult.Errors.Select(error => error.Description)));
        var roleResult = await userManager.AddToRoleAsync(employee, role);
        Assert.True(
            roleResult.Succeeded,
            string.Join("; ", roleResult.Errors.Select(error => error.Description)));
        return employee;
    }

    private static async Task<string> LoginAsync(HttpClient client, Employee employee)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new { userName = employee.UserName, password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = await response.Content.ReadFromJsonAsync<EmployeeLoginResponse>();
        Assert.NotNull(login);
        return login.AccessToken;
    }

    private static async Task<GuestAccessResponse> GetGuestAccessAsync(
        HttpClient client,
        Guid publicCode)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/guest/access",
            new { tableCode = publicCode.ToString("D") });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var access = await response.Content.ReadFromJsonAsync<GuestAccessResponse>();
        Assert.NotNull(access);
        return access;
    }

    private static async Task<HttpResponseMessage> PostGuestOrderAsync(
        HttpClient client,
        string token,
        string idempotencyKey,
        Guid drinkId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/guest/orders")
        {
            Content = JsonContent.Create(new[] { new { drinkId, quantity = 1 } })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("Idempotency-Key", idempotencyKey);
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

    private static HubConnection BuildConnection(GuestApiFactory factory, string? token)
    {
        return new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/staff"), options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult(token);
            })
            .Build();
    }

    private static async Task<HubConnection> StartConnectionAsync(
        GuestApiFactory factory,
        string token)
    {
        var connection = BuildConnection(factory, token);
        try
        {
            await connection.StartAsync().WaitAsync(NotificationTimeout);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static NotificationListener Listen(HubConnection connection)
    {
        var completion = new TaskCompletionSource<JsonElement>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var subscription = connection.On<JsonElement>(
            "changed",
            message => completion.TrySetResult(message));
        return new NotificationListener(completion, subscription);
    }

    private static string? GetNotificationType(JsonElement message)
    {
        Assert.Equal(JsonValueKind.Object, message.ValueKind);
        Assert.Equal("type", Assert.Single(message.EnumerateObject()).Name);
        return message.GetProperty("type").GetString();
    }

    private static async Task AssertNoNotificationAsync(NotificationListener listener)
    {
        await Task.Delay(NoNotificationWindow);
        Assert.False(listener.Completion.Task.IsCompleted);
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

    private sealed class NotificationListener(
        TaskCompletionSource<JsonElement> completion,
        IDisposable subscription) : IDisposable
    {
        public TaskCompletionSource<JsonElement> Completion { get; } = completion;

        public Task<JsonElement> ReceiveAsync()
        {
            return Completion.Task.WaitAsync(NotificationTimeout);
        }

        public void Dispose()
        {
            subscription.Dispose();
        }
    }

    private sealed class ThrowingStaffNotifier : IStaffNotifier
    {
        public Task NotifyAsync(string type, IEnumerable<Guid?> waiterIds)
        {
            throw new InvalidOperationException("Simulated notification failure.");
        }
    }
}
