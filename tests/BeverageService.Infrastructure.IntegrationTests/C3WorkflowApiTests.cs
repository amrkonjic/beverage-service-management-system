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
using Microsoft.Extensions.DependencyInjection;

namespace BeverageService.Infrastructure.IntegrationTests;

[Collection(PostgreSqlCollection.Name)]
public sealed class C3WorkflowApiTests(PostgreSqlFixture fixture)
{
    private const string Password = "C3!Passw0rd";

    [Fact]
    public async Task ManagerResolvesInterventionAndAuditOmitsTheNote()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiter = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter, "Delivering Waiter");
        var manager = await CreateEmployeeAsync(factory, EmployeeRoles.Manager, "Test Manager");
        var table = CreateAssignedTable(NextTableNumber(), waiter.Id);
        var session = TableSession.Open(table.Id, factory.Clock.GetUtcNow());
        var order = CreateDeliveredOrder(session.Id, waiter.Id, DeliveryOutcome.WithIssue);
        await SaveAsync(table, session, order);
        var managerToken = await LoginAsync(client, manager);

        var response = await ResolveAsync(
            client,
            order.Id,
            managerToken,
            "  Reviewed and resolved.  ");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<ManagerInterventionActionResponse>();
        Assert.NotNull(result);
        Assert.Equal(order.Id, result.OrderId);
        Assert.Equal(nameof(InterventionStatus.Resolved), result.InterventionStatus);
        Assert.Equal(manager.Id, result.ResolvedByManagerId);
        Assert.Equal("Reviewed and resolved.", result.ResolutionNote);

        await using var verifyContext = fixture.CreateDbContext();
        var savedOrder = await verifyContext.Orders.SingleAsync(item => item.Id == order.Id);
        Assert.Equal(InterventionStatus.Resolved, savedOrder.InterventionStatus);
        Assert.Equal(manager.Id, savedOrder.InterventionResolvedByManagerId);
        Assert.Equal("Reviewed and resolved.", savedOrder.InterventionResolutionNote);
        var audit = await verifyContext.AuditEntries.SingleAsync(entry =>
            entry.EntityId == order.Id
            && entry.Action == AuditActions.InterventionResolved);
        Assert.Equal(manager.Id, audit.ActorEmployeeId);
        Assert.Equal(table.Id, audit.TableId);
        Assert.Null(audit.Details);
    }

    [Fact]
    public async Task ResolveInterventionValidatesNotesAndInterventionState()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiter = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter, "Waiter");
        var manager = await CreateEmployeeAsync(factory, EmployeeRoles.Manager, "Manager");
        var table = CreateAssignedTable(NextTableNumber(), waiter.Id);
        var session = TableSession.Open(table.Id, factory.Clock.GetUtcNow());
        var pendingOrder = CreateDeliveredOrder(session.Id, waiter.Id, DeliveryOutcome.WithIssue);
        var resolvedOrder = CreateDeliveredOrder(session.Id, waiter.Id, DeliveryOutcome.WithIssue);
        resolvedOrder.ResolveIntervention(manager.Id, "Already resolved.");
        var noInterventionOrder = CreateDeliveredOrder(
            session.Id,
            waiter.Id,
            DeliveryOutcome.WithoutIssue);
        await SaveAsync(table, session, pendingOrder, resolvedOrder, noInterventionOrder);
        var managerToken = await LoginAsync(client, manager);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await ResolveAsync(client, pendingOrder.Id, managerToken, "")).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await ResolveAsync(client, pendingOrder.Id, managerToken, "   ")).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await ResolveAsync(
                client,
                pendingOrder.Id,
                managerToken,
                new string('x', Order.MaximumInterventionResolutionNoteLength + 1))).StatusCode);
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await ResolveAsync(client, noInterventionOrder.Id, managerToken, "Reviewed.")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await ResolveAsync(client, resolvedOrder.Id, managerToken, "Second resolution.")).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await ResolveAsync(client, Guid.NewGuid(), managerToken, "Missing order.")).StatusCode);

        await using var verifyContext = fixture.CreateDbContext();
        Assert.Equal(InterventionStatus.Pending, (await verifyContext.Orders.SingleAsync(item =>
            item.Id == pendingOrder.Id)).InterventionStatus);
        Assert.False(await verifyContext.AuditEntries.AnyAsync(entry =>
            entry.Action == AuditActions.InterventionResolved
            && (entry.EntityId == pendingOrder.Id
                || entry.EntityId == resolvedOrder.Id
                || entry.EntityId == noInterventionOrder.Id)));
    }

    [Fact]
    public async Task ManagerEndpointsRequireManagerEmployeeAuthentication()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiter = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter, "Waiter");
        var manager = await CreateEmployeeAsync(factory, EmployeeRoles.Manager, "Manager");
        var table = Table.Create(NextTableNumber());
        await SaveAsync(table);
        var guestAccess = await GetGuestAccessAsync(client, table.PublicCode);

        foreach (var route in new[]
        {
            "/api/manager/interventions",
            $"/api/manager/orders/{Guid.NewGuid():D}/resolve-intervention"
        })
        {
            var method = route.EndsWith("/interventions", StringComparison.Ordinal)
                ? HttpMethod.Get
                : HttpMethod.Post;
            var body = method == HttpMethod.Post ? new { note = "Reviewed." } : null;
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await SendAsync(
                    client,
                    method,
                    route,
                    await LoginAsync(client, waiter),
                    body)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                (await SendAsync(client, method, route, guestAccess.AccessToken, body)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                (await SendAsync(client, method, route, token: null, body)).StatusCode);
        }

        Assert.Equal(
            HttpStatusCode.OK,
            (await SendAsync(
                client,
                HttpMethod.Get,
                "/api/manager/interventions",
                await LoginAsync(client, manager))).StatusCode);
    }

    [Fact]
    public async Task InterventionListIncludesWaiterAndOnlyPendingInterventionsInOldestFirstOrder()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiter = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter, "Visible Waiter");
        var manager = await CreateEmployeeAsync(factory, EmployeeRoles.Manager, "Manager");
        var firstTable = CreateAssignedTable(NextTableNumber(), waiter.Id);
        var secondTable = CreateAssignedTable(NextTableNumber(), waiter.Id);
        var firstSession = TableSession.Open(firstTable.Id, factory.Clock.GetUtcNow());
        var secondSession = TableSession.Open(secondTable.Id, factory.Clock.GetUtcNow());
        var firstPending = CreateDeliveredOrder(
            firstSession.Id,
            waiter.Id,
            DeliveryOutcome.WithIssue);
        firstPending.ResolveIntervention(manager.Id, "Resolved and hidden.");
        var missingWaiterId = Guid.NewGuid();
        var secondPending = CreateDeliveredOrder(
            secondSession.Id,
            missingWaiterId,
            DeliveryOutcome.WithIssue);
        var latestPending = CreateDeliveredOrder(
            secondSession.Id,
            waiter.Id,
            DeliveryOutcome.WithIssue);
        await SaveAsync(
            firstTable,
            secondTable,
            firstSession,
            secondSession,
            firstPending,
            secondPending,
            latestPending);
        var managerToken = await LoginAsync(client, manager);

        var response = await SendAsync(
            client,
            HttpMethod.Get,
            "/api/manager/interventions",
            managerToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var interventions = await response.Content.ReadFromJsonAsync<ManagerInterventionResponse[]>();
        Assert.NotNull(interventions);
        var targetOrderIds = new[] { firstPending.Id, secondPending.Id, latestPending.Id };
        var relevantInterventions = interventions
            .Where(item => targetOrderIds.Contains(item.OrderId))
            .ToArray();
        Assert.Equal(2, relevantInterventions.Length);
        Assert.Equal(
            relevantInterventions.OrderBy(item => item.DeliveredAt).Select(item => item.OrderId),
            relevantInterventions.Select(item => item.OrderId));
        Assert.Contains(relevantInterventions, item => item.OrderId == secondPending.Id);
        Assert.Contains(relevantInterventions, item => item.OrderId == latestPending.Id);
        Assert.DoesNotContain(relevantInterventions, item => item.OrderId == firstPending.Id);

        var missingEmployee = Assert.Single(
            relevantInterventions,
            item => item.OrderId == secondPending.Id);
        Assert.Equal(secondTable.Number, missingEmployee.TableNumber);
        Assert.Equal(missingWaiterId, missingEmployee.WaiterId);
        Assert.Null(missingEmployee.WaiterDisplayName);
        Assert.NotNull(missingEmployee.DeliveredAt);
        Assert.Equal("Water", Assert.Single(missingEmployee.Items).Name);
        Assert.Equal(1, Assert.Single(missingEmployee.Items).Quantity);

        var waiterRow = Assert.Single(
            relevantInterventions,
            item => item.OrderId == latestPending.Id);
        Assert.Equal(waiter.Id, waiterRow.WaiterId);
        Assert.Equal("Visible Waiter", waiterRow.WaiterDisplayName);
        Assert.NotNull(waiterRow.DeliveredAt);

        var resolveResponse = await ResolveAsync(
            client,
            secondPending.Id,
            managerToken,
            "Reviewed.");
        Assert.Equal(HttpStatusCode.OK, resolveResponse.StatusCode);
        var afterResolution = await SendAsync(
            client,
            HttpMethod.Get,
            "/api/manager/interventions",
            managerToken);
        var remaining = await afterResolution.Content.ReadFromJsonAsync<ManagerInterventionResponse[]>();
        Assert.NotNull(remaining);
        Assert.DoesNotContain(remaining, item => item.OrderId == secondPending.Id);
        Assert.Contains(remaining, item => item.OrderId == latestPending.Id);
    }

    [Fact]
    public async Task TenConcurrentResolutionsProduceOneSuccessConflictAndAuditEachTime()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiter = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter, "Waiter");
        var manager = await CreateEmployeeAsync(factory, EmployeeRoles.Manager, "Manager");
        var managerToken = await LoginAsync(client, manager);

        for (var attempt = 0; attempt < 10; attempt++)
        {
            var table = CreateAssignedTable(NextTableNumber(), waiter.Id);
            var session = TableSession.Open(table.Id, factory.Clock.GetUtcNow());
            var order = CreateDeliveredOrder(
                session.Id,
                waiter.Id,
                DeliveryOutcome.WithIssue);
            await SaveAsync(table, session, order);

            var gate = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var requests = new[]
            {
                ResolveAfterGateAsync(gate.Task, client, order.Id, managerToken, "Resolved A."),
                ResolveAfterGateAsync(gate.Task, client, order.Id, managerToken, "Resolved B.")
            };
            gate.SetResult(true);
            var responses = await Task.WhenAll(requests);

            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.OK));
            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
            Assert.DoesNotContain(responses, response => (int)response.StatusCode >= 500);
            foreach (var response in responses)
            {
                response.Dispose();
            }

            await using var verifyContext = fixture.CreateDbContext();
            Assert.Equal(1, await verifyContext.AuditEntries.CountAsync(entry =>
                entry.EntityId == order.Id
                && entry.Action == AuditActions.InterventionResolved));
        }
    }

    [Fact]
    public async Task AssignedWaiterClosesSessionAndTableBecomesFree()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiter = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter, "Assigned Waiter");
        var table = CreateAssignedTable(NextTableNumber(), waiter.Id);
        var session = TableSession.Open(table.Id, factory.Clock.GetUtcNow());
        var deliveredOrder = CreateDeliveredOrder(
            session.Id,
            waiter.Id,
            DeliveryOutcome.WithoutIssue);
        await SaveAsync(table, session, deliveredOrder);
        var waiterToken = await LoginAsync(client, waiter);

        var response = await CloseAsync(client, session.Id, waiterToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var closed = await response.Content.ReadFromJsonAsync<CloseSessionResponse>();
        Assert.NotNull(closed);
        Assert.Equal(session.Id, closed.SessionId);
        Assert.Equal(nameof(TableSessionStatus.Closed), closed.Status);
        Assert.Equal(waiter.Id, closed.ClosedByEmployeeId);

        await using (var verifyContext = fixture.CreateDbContext())
        {
            var savedSession = await verifyContext.TableSessions.SingleAsync(item => item.Id == session.Id);
            Assert.Equal(TableSessionStatus.Closed, savedSession.Status);
            Assert.Equal(waiter.Id, savedSession.ClosedByEmployeeId);
            var audit = await verifyContext.AuditEntries.SingleAsync(entry =>
                entry.EntityId == session.Id
                && entry.Action == AuditActions.SessionClosed);
            Assert.Equal(waiter.Id, audit.ActorEmployeeId);
            Assert.Equal(table.Id, audit.TableId);
        }

        var tablesResponse = await SendAsync(
            client,
            HttpMethod.Get,
            "/api/waiter/tables",
            waiterToken);
        var tables = await tablesResponse.Content.ReadFromJsonAsync<WaiterTableResponse[]>();
        Assert.NotNull(tables);
        var waiterTable = Assert.Single(tables);
        Assert.Equal(table.Id, waiterTable.TableId);
        Assert.Null(waiterTable.ActiveSessionId);
        Assert.Equal(0, waiterTable.UndeliveredOrderCount);
        Assert.Equal(0, waiterTable.PendingInterventionCount);
    }

    [Fact]
    public async Task ManagerCanCloseAnySessionButOtherWaiterCannotAndInvalidSessionsAreRejected()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var assignedWaiter = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter, "Assigned");
        var otherWaiter = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter, "Other");
        var manager = await CreateEmployeeAsync(factory, EmployeeRoles.Manager, "Manager");
        var table = CreateAssignedTable(NextTableNumber(), assignedWaiter.Id);
        var session = TableSession.Open(table.Id, factory.Clock.GetUtcNow());
        var order = CreateDeliveredOrder(session.Id, assignedWaiter.Id, DeliveryOutcome.WithoutIssue);
        await SaveAsync(table, session, order);
        var otherToken = await LoginAsync(client, otherWaiter);
        var managerToken = await LoginAsync(client, manager);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await CloseAsync(client, session.Id, otherToken)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await CloseAsync(client, Guid.NewGuid(), managerToken)).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await CloseAsync(client, session.Id, managerToken)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await CloseAsync(client, session.Id, managerToken)).StatusCode);

        await using var verifyContext = fixture.CreateDbContext();
        Assert.Equal(1, await verifyContext.AuditEntries.CountAsync(entry =>
            entry.EntityId == session.Id && entry.Action == AuditActions.SessionClosed));
    }

    [Fact]
    public async Task PendingInterventionBlocksClosureUntilManagerResolvesIt()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiter = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter, "Assigned");
        var manager = await CreateEmployeeAsync(factory, EmployeeRoles.Manager, "Manager");
        var table = CreateAssignedTable(NextTableNumber(), waiter.Id);
        var session = TableSession.Open(table.Id, factory.Clock.GetUtcNow());
        var order = CreateDeliveredOrder(session.Id, waiter.Id, DeliveryOutcome.WithIssue);
        await SaveAsync(table, session, order);
        var waiterToken = await LoginAsync(client, waiter);
        var managerToken = await LoginAsync(client, manager);

        var rejected = await CloseAsync(client, session.Id, waiterToken);
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.Contains(
            "manager intervention is pending",
            await rejected.Content.ReadAsStringAsync(),
            StringComparison.OrdinalIgnoreCase);

        Assert.Equal(
            HttpStatusCode.OK,
            (await ResolveAsync(client, order.Id, managerToken, "Reviewed.")).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await CloseAsync(client, session.Id, waiterToken)).StatusCode);

        await using var verifyContext = fixture.CreateDbContext();
        Assert.Equal(1, await verifyContext.AuditEntries.CountAsync(entry =>
            entry.EntityId == session.Id && entry.Action == AuditActions.SessionClosed));
    }

    [Fact]
    public async Task UndeliveredOrdersBlockClosureAndDoNotCreateAuditEntries()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiter = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter, "Assigned");
        var table = CreateAssignedTable(NextTableNumber(), waiter.Id);
        var session = TableSession.Open(table.Id, factory.Clock.GetUtcNow());
        var order = Order.Create(session.Id, Guid.NewGuid().ToString("D"), [CreateOrderItem()]);
        order.Claim(waiter.Id);
        await SaveAsync(table, session, order);
        var waiterToken = await LoginAsync(client, waiter);

        var rejected = await CloseAsync(client, session.Id, waiterToken);

        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.Contains(
            "undelivered order",
            await rejected.Content.ReadAsStringAsync(),
            StringComparison.OrdinalIgnoreCase);
        await using (var verifyContext = fixture.CreateDbContext())
        {
            Assert.Equal(
                TableSessionStatus.Active,
                (await verifyContext.TableSessions.SingleAsync(item => item.Id == session.Id)).Status);
            Assert.False(await verifyContext.AuditEntries.AnyAsync(entry =>
                entry.EntityId == session.Id && entry.Action == AuditActions.SessionClosed));
        }

        await using (var updateContext = fixture.CreateDbContext())
        {
            var savedOrder = await updateContext.Orders.SingleAsync(item => item.Id == order.Id);
            savedOrder.MarkDelivered(DeliveryOutcome.WithoutIssue);
            await updateContext.SaveChangesAsync();
        }

        Assert.Equal(
            HttpStatusCode.OK,
            (await CloseAsync(client, session.Id, waiterToken)).StatusCode);
    }

    [Fact]
    public async Task ClosingThroughApiRejectsOldGuestTokensAndNewScanOpensNewSession()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiter = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter, "Assigned");
        var table = CreateAssignedTable(NextTableNumber(), waiter.Id);
        var drink = Drink.Create("Water", 2m);
        await SaveAsync(table, drink);

        var oldPreOrderToken = await GetGuestAccessAsync(client, table.PublicCode);
        var firstOrderResponse = await PostGuestOrderAsync(
            client,
            oldPreOrderToken.AccessToken,
            Guid.NewGuid().ToString("D"),
            drink.Id);
        Assert.Equal(HttpStatusCode.Created, firstOrderResponse.StatusCode);
        var firstOrder = await firstOrderResponse.Content.ReadFromJsonAsync<GuestOrderResponse>();
        Assert.NotNull(firstOrder);

        await using (var updateContext = fixture.CreateDbContext())
        {
            var order = await updateContext.Orders.SingleAsync(item => item.Id == firstOrder.OrderId);
            order.Claim(waiter.Id);
            order.MarkDelivered(DeliveryOutcome.WithoutIssue);
            await updateContext.SaveChangesAsync();
        }

        var waiterToken = await LoginAsync(client, waiter);
        Assert.Equal(
            HttpStatusCode.OK,
            (await CloseAsync(client, firstOrder.SessionId, waiterToken)).StatusCode);

        var tablesResponse = await SendAsync(
            client,
            HttpMethod.Get,
            "/api/waiter/tables",
            waiterToken);
        var tables = await tablesResponse.Content.ReadFromJsonAsync<WaiterTableResponse[]>();
        Assert.NotNull(tables);
        Assert.Null(Assert.Single(tables).ActiveSessionId);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await PostGuestOrderAsync(
                client,
                firstOrder.SessionToken!,
                Guid.NewGuid().ToString("D"),
                drink.Id)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await PostGuestOrderAsync(
                client,
                oldPreOrderToken.AccessToken,
                Guid.NewGuid().ToString("D"),
                drink.Id)).StatusCode);

        factory.Clock.Advance(TimeSpan.FromSeconds(2));
        var newAccess = await GetGuestAccessAsync(client, table.PublicCode);
        var newOrderResponse = await PostGuestOrderAsync(
            client,
            newAccess.AccessToken,
            Guid.NewGuid().ToString("D"),
            drink.Id);

        Assert.Equal(HttpStatusCode.Created, newOrderResponse.StatusCode);
        var newOrder = await newOrderResponse.Content.ReadFromJsonAsync<GuestOrderResponse>();
        Assert.NotNull(newOrder);
        Assert.NotEqual(firstOrder.SessionId, newOrder.SessionId);

        var finalTablesResponse = await SendAsync(
            client,
            HttpMethod.Get,
            "/api/waiter/tables",
            waiterToken);
        var finalTables = await finalTablesResponse.Content.ReadFromJsonAsync<WaiterTableResponse[]>();
        Assert.NotNull(finalTables);
        Assert.Equal(newOrder.SessionId, Assert.Single(finalTables).ActiveSessionId);
    }

    [Fact]
    public async Task TenConcurrentWaiterAndManagerClosuresProduceOneSuccessAndAuditEachTime()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var waiter = await CreateEmployeeAsync(factory, EmployeeRoles.Waiter, "Assigned");
        var manager = await CreateEmployeeAsync(factory, EmployeeRoles.Manager, "Manager");
        var waiterToken = await LoginAsync(client, waiter);
        var managerToken = await LoginAsync(client, manager);

        for (var attempt = 0; attempt < 10; attempt++)
        {
            var table = CreateAssignedTable(NextTableNumber(), waiter.Id);
            var session = TableSession.Open(table.Id, factory.Clock.GetUtcNow());
            await SaveAsync(table, session);

            var gate = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var requests = new[]
            {
                CloseAfterGateAsync(gate.Task, client, session.Id, waiterToken),
                CloseAfterGateAsync(gate.Task, client, session.Id, managerToken)
            };
            gate.SetResult(true);
            var responses = await Task.WhenAll(requests);

            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.OK));
            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
            Assert.DoesNotContain(responses, response => (int)response.StatusCode >= 500);
            foreach (var response in responses)
            {
                response.Dispose();
            }

            await using var verifyContext = fixture.CreateDbContext();
            Assert.Equal(1, await verifyContext.AuditEntries.CountAsync(entry =>
                entry.EntityId == session.Id
                && entry.Action == AuditActions.SessionClosed));
        }
    }

    private GuestApiFactory CreateFactory()
    {
        return new GuestApiFactory(fixture.ConnectionString);
    }

    private async Task<Employee> CreateEmployeeAsync(
        GuestApiFactory factory,
        string role,
        string displayName)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Employee>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        if (!await roleManager.RoleExistsAsync(role))
        {
            var roleResult = await roleManager.CreateAsync(new IdentityRole<Guid>(role));
            Assert.True(roleResult.Succeeded);
        }

        var userName = $"c3-{Guid.NewGuid():N}@bsms.local";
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
        Assert.True(
            createResult.Succeeded,
            string.Join("; ", createResult.Errors.Select(error => error.Description)));
        var assignment = await userManager.AddToRoleAsync(employee, role);
        Assert.True(
            assignment.Succeeded,
            string.Join("; ", assignment.Errors.Select(error => error.Description)));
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

    private static Task<HttpResponseMessage> ResolveAsync(
        HttpClient client,
        Guid orderId,
        string token,
        string note)
    {
        return SendAsync(
            client,
            HttpMethod.Post,
            $"/api/manager/orders/{orderId:D}/resolve-intervention",
            token,
            new { note });
    }

    private static Task<HttpResponseMessage> CloseAsync(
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

    private static Task<HttpResponseMessage> ResolveAfterGateAsync(
        Task<bool> gate,
        HttpClient client,
        Guid orderId,
        string token,
        string note)
    {
        return SendAfterGateAsync(
            gate,
            () => ResolveAsync(client, orderId, token, note));
    }

    private static Task<HttpResponseMessage> CloseAfterGateAsync(
        Task<bool> gate,
        HttpClient client,
        Guid sessionId,
        string token)
    {
        return SendAfterGateAsync(gate, () => CloseAsync(client, sessionId, token));
    }

    private static async Task<HttpResponseMessage> SendAfterGateAsync(
        Task<bool> gate,
        Func<Task<HttpResponseMessage>> send)
    {
        await gate;
        return await send();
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

    private static Table CreateAssignedTable(int number, Guid waiterId)
    {
        var table = Table.Create(number);
        table.AssignTo(waiterId);
        return table;
    }

    private static Order CreateDeliveredOrder(
        Guid sessionId,
        Guid waiterId,
        DeliveryOutcome outcome)
    {
        var order = Order.Create(
            sessionId,
            Guid.NewGuid().ToString("D"),
            [CreateOrderItem()]);
        order.Claim(waiterId);
        order.MarkDelivered(outcome);
        return order;
    }

    private static OrderItem CreateOrderItem()
    {
        return OrderItem.Create(Guid.NewGuid(), "Water", 2m, 1);
    }

    private static int NextTableNumber()
    {
        return Random.Shared.Next(1_000, int.MaxValue);
    }
}
