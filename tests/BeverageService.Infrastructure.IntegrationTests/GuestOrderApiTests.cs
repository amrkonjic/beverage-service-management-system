using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BeverageService.Api.Models;
using BeverageService.Api.Services;
using BeverageService.Domain;
using BeverageService.Infrastructure.Auditing;
using BeverageService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace BeverageService.Infrastructure.IntegrationTests;

[Collection(PostgreSqlCollection.Name)]
public sealed class GuestOrderApiTests(PostgreSqlFixture fixture)
{
    [Fact]
    public async Task FirstOrderCreatesSessionAndNextOrderReusesIt()
    {
        var table = Table.Create(NextTableNumber());
        var drink = Drink.Create("Water", 2.25m);
        await SaveAsync(table, drink);
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var preOrderToken = await GetAccessTokenAsync(client, table.PublicCode);
        var firstIdempotencyKey = NewKey();

        var firstResponse = await PostOrderAsync(
            client,
            preOrderToken,
            firstIdempotencyKey,
            [new { drinkId = drink.Id, quantity = 1 }]);

        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        var firstOrder = await ReadOrderAsync(firstResponse);
        Assert.NotNull(firstOrder.SessionToken);

        var secondResponse = await PostOrderAsync(
            client,
            firstOrder.SessionToken,
            NewKey(),
            [new { drinkId = drink.Id, quantity = 2 }]);

        Assert.Equal(HttpStatusCode.Created, secondResponse.StatusCode);
        var secondOrder = await ReadOrderAsync(secondResponse);
        Assert.Equal(firstOrder.SessionId, secondOrder.SessionId);

        await using var dbContext = fixture.CreateDbContext();
        Assert.Equal(2, await dbContext.Orders.CountAsync(
            order => order.TableSessionId == firstOrder.SessionId));
        Assert.Equal(1, await dbContext.TableSessions.CountAsync(
            session => session.TableId == table.Id
                && session.Status == TableSessionStatus.Active));
        Assert.Equal(1, await dbContext.AuditEntries.CountAsync(entry =>
            entry.TableId == table.Id && entry.Action == AuditActions.SessionOpened));
        Assert.Equal(2, await dbContext.AuditEntries.CountAsync(entry =>
            entry.TableId == table.Id && entry.Action == AuditActions.OrderSubmitted));

        var repeatResponse = await PostOrderAsync(
            client,
            preOrderToken,
            firstIdempotencyKey,
            [new { drinkId = drink.Id, quantity = 1 }]);
        Assert.Equal(HttpStatusCode.OK, repeatResponse.StatusCode);
        await using var verifyContext = fixture.CreateDbContext();
        Assert.Equal(1, await verifyContext.AuditEntries.CountAsync(entry =>
            entry.TableId == table.Id && entry.Action == AuditActions.SessionOpened));
        Assert.Equal(2, await verifyContext.AuditEntries.CountAsync(entry =>
            entry.TableId == table.Id && entry.Action == AuditActions.OrderSubmitted));
    }

    [Fact]
    public async Task FirstGuestOrderWritesOneSessionAndOrderAuditAndIdempotentRepeatAddsNone()
    {
        var table = Table.Create(NextTableNumber());
        var drink = Drink.Create("Water", 2.25m);
        await SaveAsync(table, drink);
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var token = await GetAccessTokenAsync(client, table.PublicCode);
        var key = NewKey();

        var firstResponse = await PostOrderAsync(
            client,
            token,
            key,
            [new { drinkId = drink.Id, quantity = 1 }]);
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        var firstOrder = await ReadOrderAsync(firstResponse);

        await using (var firstContext = fixture.CreateDbContext())
        {
            Assert.Equal(1, await firstContext.AuditEntries.CountAsync(entry =>
                entry.TableId == table.Id && entry.Action == AuditActions.SessionOpened));
            Assert.Equal(1, await firstContext.AuditEntries.CountAsync(entry =>
                entry.TableId == table.Id && entry.Action == AuditActions.OrderSubmitted));
        }

        var repeatedResponse = await PostOrderAsync(
            client,
            token,
            key,
            [new { drinkId = drink.Id, quantity = 1 }]);
        Assert.Equal(HttpStatusCode.OK, repeatedResponse.StatusCode);
        var repeatedOrder = await ReadOrderAsync(repeatedResponse);
        Assert.Equal(firstOrder.OrderId, repeatedOrder.OrderId);

        await using var verifyContext = fixture.CreateDbContext();
        Assert.Equal(1, await verifyContext.AuditEntries.CountAsync(entry =>
            entry.TableId == table.Id && entry.Action == AuditActions.SessionOpened));
        Assert.Equal(1, await verifyContext.AuditEntries.CountAsync(entry =>
            entry.TableId == table.Id && entry.Action == AuditActions.OrderSubmitted));
    }

    [Fact]
    public async Task FiveConcurrentFirstOrdersCreateOneSessionAndAllOrders()
    {
        var table = Table.Create(NextTableNumber());
        var drink = Drink.Create("Water", 2.25m);
        await SaveAsync(table, drink);
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var tokens = new string[5];
        for (var index = 0; index < tokens.Length; index++)
        {
            tokens[index] = await GetAccessTokenAsync(client, table.PublicCode);
        }

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = tokens
            .Select((token, index) => SendAfterGateAsync(
                gate.Task,
                client,
                token,
                NewKey(),
                [new { drinkId = drink.Id, quantity = 1 }]))
            .ToArray();
        gate.SetResult();

        var responses = await Task.WhenAll(requests);
        try
        {
            Assert.All(responses, response =>
                Assert.Equal(HttpStatusCode.Created, response.StatusCode));
            var orders = await Task.WhenAll(responses.Select(ReadOrderAsync));
            Assert.All(orders, order =>
                Assert.Equal(orders[0].SessionId, order.SessionId));

            await using var dbContext = fixture.CreateDbContext();
            Assert.Equal(5, await dbContext.Orders.CountAsync(
                order => order.TableSessionId == orders[0].SessionId));
            Assert.Equal(1, await dbContext.TableSessions.CountAsync(
                session => session.TableId == table.Id
                    && session.Status == TableSessionStatus.Active));
            Assert.Equal(1, await dbContext.AuditEntries.CountAsync(entry =>
                entry.TableId == table.Id && entry.Action == AuditActions.SessionOpened));
            Assert.Equal(5, await dbContext.AuditEntries.CountAsync(entry =>
                entry.TableId == table.Id && entry.Action == AuditActions.OrderSubmitted));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task RepeatedIdempotencyKeyReturnsOriginalOrderAndRejectsAnotherTable()
    {
        var firstTable = Table.Create(NextTableNumber());
        var secondTable = Table.Create(NextTableNumber());
        var drink = Drink.Create("Water", 2.25m);
        await SaveAsync(firstTable, secondTable, drink);
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var firstToken = await GetAccessTokenAsync(client, firstTable.PublicCode);
        var secondToken = await GetAccessTokenAsync(client, secondTable.PublicCode);
        var key = NewKey();

        var firstResponse = await PostOrderAsync(
            client,
            firstToken,
            key,
            [new { drinkId = drink.Id, quantity = 1 }]);
        var firstOrder = await ReadOrderAsync(firstResponse);

        var repeatedResponse = await PostOrderAsync(
            client,
            firstToken,
            key,
            [new { drinkId = Guid.NewGuid(), quantity = 0 }]);
        Assert.Equal(HttpStatusCode.OK, repeatedResponse.StatusCode);
        var repeatedOrder = await ReadOrderAsync(repeatedResponse);
        Assert.Equal(firstOrder.OrderId, repeatedOrder.OrderId);

        var otherTableResponse = await PostOrderAsync(
            client,
            secondToken,
            key,
            [new { drinkId = drink.Id, quantity = 1 }]);
        Assert.Equal(HttpStatusCode.Conflict, otherTableResponse.StatusCode);
        AssertProblemDetails(otherTableResponse);

        await using var dbContext = fixture.CreateDbContext();
        Assert.Equal(1, await dbContext.Orders.CountAsync(order => order.IdempotencyKey == key));
    }

    [Fact]
    public async Task MissingOrInvalidIdempotencyKeyReturnsBadRequest()
    {
        var table = Table.Create(NextTableNumber());
        var drink = Drink.Create("Water", 2.25m);
        await SaveAsync(table, drink);
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var token = await GetAccessTokenAsync(client, table.PublicCode);
        var items = new[] { new { drinkId = drink.Id, quantity = 1 } };

        var missing = await PostOrderAsync(client, token, null, items);
        var invalid = await PostOrderAsync(client, token, "not-a-uuid", items);

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        AssertProblemDetails(missing);
        AssertProblemDetails(invalid);
    }

    [Fact]
    public async Task FiveConcurrentRequestsWithSameKeyReturnOneOrder()
    {
        var table = Table.Create(NextTableNumber());
        var drink = Drink.Create("Water", 2.25m);
        await SaveAsync(table, drink);
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var token = await GetAccessTokenAsync(client, table.PublicCode);
        var key = NewKey();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = Enumerable.Range(0, 5)
            .Select(_ => SendAfterGateAsync(
                gate.Task,
                client,
                token,
                key,
                [new { drinkId = drink.Id, quantity = 1 }]))
            .ToArray();
        gate.SetResult();

        var responses = await Task.WhenAll(requests);
        try
        {
            Assert.All(responses, response =>
                Assert.True(
                    response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created,
                    $"Unexpected response status: {(int)response.StatusCode}"));
            var orders = await Task.WhenAll(responses.Select(ReadOrderAsync));
            Assert.All(orders, order => Assert.Equal(orders[0].OrderId, order.OrderId));

            await using var dbContext = fixture.CreateDbContext();
            Assert.Equal(1, await dbContext.Orders.CountAsync(order => order.IdempotencyKey == key));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task InvalidOrderItemsReturnProblemDetailsAndPriceComesFromDatabase()
    {
        var table = Table.Create(NextTableNumber());
        var available = Drink.Create("Water", 2.25m);
        var unavailable = Drink.Create("Cola", 3.50m, isAvailable: false);
        await SaveAsync(table, available, unavailable);
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var token = await GetAccessTokenAsync(client, table.PublicCode);
        var invalidCases = new object[][]
        {
            [],
            [new { drinkId = unavailable.Id, quantity = 1 }],
            [new { drinkId = Guid.NewGuid(), quantity = 1 }],
            [new { drinkId = available.Id, quantity = 0 }],
            [new { drinkId = available.Id, quantity = 21 }],
            [
                new { drinkId = available.Id, quantity = 1 },
                new { drinkId = available.Id, quantity = 1 }
            ]
        };
        int existingOrderCount;
        await using (var beforeContext = fixture.CreateDbContext())
        {
            existingOrderCount = await beforeContext.Orders.CountAsync();
        }

        foreach (var invalidItems in invalidCases)
        {
            var response = await PostOrderAsync(client, token, NewKey(), invalidItems);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            AssertProblemDetails(response);
            using var problem = await JsonDocument.ParseAsync(
                await response.Content.ReadAsStreamAsync());
            Assert.True(problem.RootElement.TryGetProperty("errors", out var errors));
            Assert.NotEmpty(errors.EnumerateArray());
        }

        await using (var verifyInvalidContext = fixture.CreateDbContext())
        {
            Assert.False(await verifyInvalidContext.TableSessions.AnyAsync(
                session => session.TableId == table.Id));
            Assert.Equal(existingOrderCount, await verifyInvalidContext.Orders.CountAsync());
            Assert.False(await verifyInvalidContext.AuditEntries.AnyAsync(
                entry => entry.TableId == table.Id));
        }

        var priceSpoofResponse = await PostOrderAsync(
            client,
            token,
            NewKey(),
            [new { drinkId = available.Id, quantity = 1, unitPrice = 0.01m }]);
        Assert.Equal(HttpStatusCode.Created, priceSpoofResponse.StatusCode);
        var priceSpoofOrder = await ReadOrderAsync(priceSpoofResponse);
        Assert.Equal(2.25m, Assert.Single(priceSpoofOrder.Items).UnitPrice);

        await using var dbContext = fixture.CreateDbContext();
        Assert.Equal(1, await dbContext.Orders.CountAsync(
            order => order.TableSessionId == priceSpoofOrder.SessionId));
        var savedOrder = await dbContext.Orders
            .Include(order => order.Items)
            .SingleAsync(order => order.Id == priceSpoofOrder.OrderId);
        Assert.Equal(2.25m, Assert.Single(savedOrder.Items).UnitPrice);
    }

    [Fact]
    public async Task ClosedSessionTokensAreRejectedAndNewScanOpensANewSession()
    {
        var table = Table.Create(NextTableNumber());
        var drink = Drink.Create("Water", 2.25m);
        await SaveAsync(table, drink);
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var oldPreOrderToken = await GetAccessTokenAsync(client, table.PublicCode);
        var firstResponse = await PostOrderAsync(
            client,
            oldPreOrderToken,
            NewKey(),
            [new { drinkId = drink.Id, quantity = 1 }]);
        var firstOrder = await ReadOrderAsync(firstResponse);

        var closeAt = factory.Clock.GetUtcNow().AddSeconds(2);
        await using (var dbContext = fixture.CreateDbContext())
        {
            var session = await dbContext.TableSessions.SingleAsync(
                candidate => candidate.Id == firstOrder.SessionId);
            var orders = await dbContext.Orders
                .Where(order => order.TableSessionId == session.Id)
                .ToArrayAsync();
            var waiterId = Guid.NewGuid();
            foreach (var order in orders)
            {
                order.Claim(waiterId);
                order.MarkDelivered(DeliveryOutcome.WithoutIssue);
            }

            session.Close(Guid.NewGuid(), closeAt, orders);
            await dbContext.SaveChangesAsync();
        }
        factory.Clock.Advance(TimeSpan.FromSeconds(3));

        var sessionTokenResponse = await PostOrderAsync(
            client,
            firstOrder.SessionToken!,
            NewKey(),
            [new { drinkId = drink.Id, quantity = 1 }]);
        var oldPreOrderResponse = await PostOrderAsync(
            client,
            oldPreOrderToken,
            NewKey(),
            [new { drinkId = drink.Id, quantity = 1 }]);
        Assert.Equal(HttpStatusCode.Unauthorized, sessionTokenResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, oldPreOrderResponse.StatusCode);
        AssertProblemDetails(sessionTokenResponse);
        AssertProblemDetails(oldPreOrderResponse);
        Assert.Contains(
            "scan the QR code again",
            await oldPreOrderResponse.Content.ReadAsStringAsync(),
            StringComparison.OrdinalIgnoreCase);

        var newPreOrderToken = await GetAccessTokenAsync(client, table.PublicCode);
        var nextResponse = await PostOrderAsync(
            client,
            newPreOrderToken,
            NewKey(),
            [new { drinkId = drink.Id, quantity = 1 }]);
        Assert.Equal(HttpStatusCode.Created, nextResponse.StatusCode);
        var nextOrder = await ReadOrderAsync(nextResponse);
        Assert.NotEqual(firstOrder.SessionId, nextOrder.SessionId);
    }

    [Fact]
    public async Task PreOrderTokenCanJoinAnAlreadyActiveSession()
    {
        var table = Table.Create(NextTableNumber());
        var drink = Drink.Create("Water", 2.25m);
        await SaveAsync(table, drink);
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var firstToken = await GetAccessTokenAsync(client, table.PublicCode);
        var firstResponse = await PostOrderAsync(
            client,
            firstToken,
            NewKey(),
            [new { drinkId = drink.Id, quantity = 1 }]);
        var firstOrder = await ReadOrderAsync(firstResponse);

        var secondPreOrderToken = await GetAccessTokenAsync(client, table.PublicCode);
        var secondResponse = await PostOrderAsync(
            client,
            secondPreOrderToken,
            NewKey(),
            [new { drinkId = drink.Id, quantity = 1 }]);

        Assert.Equal(HttpStatusCode.Created, secondResponse.StatusCode);
        var secondOrder = await ReadOrderAsync(secondResponse);
        Assert.Equal(firstOrder.SessionId, secondOrder.SessionId);
    }

    [Fact]
    public async Task NonIdempotencyFailureDuringSessionRetryReturnsConflict()
    {
        var table = Table.Create(NextTableNumber());
        var drink = Drink.Create("Water", 2.25m);
        await SaveAsync(table, drink);
        const string idempotencyKey = "f2a28f42-e973-48a3-96b6-6a64cfed9ed1";
        const string triggerFunction = "bsms_test_fail_guest_order_retry";
        const string triggerName = "bsms_test_fail_guest_order_retry_trigger";
        await using (var setupContext = fixture.CreateDbContext())
        {
            await setupContext.Database.ExecuteSqlRawAsync(
                $$"""
                  CREATE OR REPLACE FUNCTION {{triggerFunction}}() RETURNS trigger
                  LANGUAGE plpgsql AS $$
                  BEGIN
                      IF NEW."IdempotencyKey" = '{{idempotencyKey}}' THEN
                          RAISE EXCEPTION 'simulated retry failure'
                              USING ERRCODE = '23505', CONSTRAINT = 'UX_Test_RetryFailure';
                      END IF;
                      RETURN NEW;
                  END;
                  $$;
                  CREATE TRIGGER {{triggerName}}
                  BEFORE INSERT ON "Orders"
                  FOR EACH ROW EXECUTE FUNCTION {{triggerFunction}}();
                  """);
        }

        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var tokenService = new GuestTokenService(
            Options.Create(new GuestTokenOptions
            {
                SigningKey = Convert.ToBase64String(new byte[32]),
                PreOrderTokenMinutes = 15,
                SessionTokenHours = 12
            }),
            clock);
        var interceptor = new CompetingSessionInterceptor(fixture, table.Id, clock);
        var options = new DbContextOptionsBuilder<BsmsDbContext>()
            .UseNpgsql(fixture.ConnectionString)
            .AddInterceptors(interceptor)
            .Options;

        try
        {
            await using var dbContext = new BsmsDbContext(options);
            var service = new GuestOrderingService(
                dbContext,
                tokenService,
                new AuditTrailWriter(dbContext, clock),
                clock,
                NullLogger<GuestOrderingService>.Instance,
                new RowLocks(dbContext, Options.Create(new RowLockOptions())),
                new NoOpStaffNotifier());
            var access = new GuestTokenAccess(
                table.Id,
                SessionId: null,
                clock.GetUtcNow());

            var exception = await Assert.ThrowsAsync<GuestRequestException>(() =>
                service.SubmitOrderAsync(
                    access,
                    idempotencyKey,
                    [new GuestOrderItemRequest(drink.Id, 1)],
                    CancellationToken.None));

            Assert.True(interceptor.InsertedCompetingSession);
            Assert.Equal((int)HttpStatusCode.Conflict, exception.StatusCode);
            Assert.Contains("Please try again", exception.Message, StringComparison.Ordinal);

            await using var verifyContext = fixture.CreateDbContext();
            Assert.Equal(1, await verifyContext.TableSessions.CountAsync(
                session => session.TableId == table.Id
                    && session.Status == TableSessionStatus.Active));
            Assert.False(await verifyContext.Orders.AnyAsync(
                order => order.IdempotencyKey == idempotencyKey));
        }
        finally
        {
            await using var cleanupContext = fixture.CreateDbContext();
            await cleanupContext.Database.ExecuteSqlRawAsync(
                $"""DROP TRIGGER IF EXISTS {triggerName} ON "Orders";""");
            await cleanupContext.Database.ExecuteSqlRawAsync(
                $"""DROP FUNCTION IF EXISTS {triggerFunction}();""");
        }
    }

    private GuestApiFactory CreateFactory()
    {
        return new GuestApiFactory(fixture.ConnectionString);
    }

    private async Task SaveAsync(params object[] entities)
    {
        await using var dbContext = fixture.CreateDbContext();
        dbContext.AddRange(entities);
        await dbContext.SaveChangesAsync();
    }

    private static async Task<string> GetAccessTokenAsync(HttpClient client, Guid tableCode)
    {
        var response = await client.PostAsJsonAsync(
            "/api/guest/access",
            new { tableCode = tableCode.ToString("D") });
        response.EnsureSuccessStatusCode();
        var access = await response.Content.ReadFromJsonAsync<GuestAccessResponse>();
        return access!.AccessToken;
    }

    private static async Task<HttpResponseMessage> PostOrderAsync(
        HttpClient client,
        string token,
        string? idempotencyKey,
        IReadOnlyCollection<object> items)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/guest/orders")
        {
            Content = JsonContent.Create(items)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> SendAfterGateAsync(
        Task gate,
        HttpClient client,
        string token,
        string idempotencyKey,
        IReadOnlyCollection<object> items)
    {
        await gate;
        return await PostOrderAsync(client, token, idempotencyKey, items);
    }

    private static async Task<GuestOrderResponse> ReadOrderAsync(HttpResponseMessage response)
    {
        var order = await response.Content.ReadFromJsonAsync<GuestOrderResponse>();
        Assert.NotNull(order);
        return order;
    }

    private static void AssertProblemDetails(HttpResponseMessage response)
    {
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);
    }

    private static string NewKey()
    {
        return Guid.NewGuid().ToString("D");
    }

    private static int NextTableNumber()
    {
        return Random.Shared.Next(1, int.MaxValue);
    }

    private sealed class CompetingSessionInterceptor(
        PostgreSqlFixture fixture,
        Guid tableId,
        TimeProvider timeProvider) : DbCommandInterceptor
    {
        private int _insertedCompetingSession;

        public bool InsertedCompetingSession => Volatile.Read(ref _insertedCompetingSession) == 1;

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("\"TableSessions\"", StringComparison.Ordinal)
                && !command.CommandText.Contains("max(", StringComparison.OrdinalIgnoreCase)
                && Interlocked.Exchange(ref _insertedCompetingSession, 1) == 0)
            {
                await using var competingContext = fixture.CreateDbContext();
                competingContext.TableSessions.Add(
                    TableSession.Open(tableId, timeProvider.GetUtcNow()));
                await competingContext.SaveChangesAsync(cancellationToken);
            }

            return result;
        }
    }
}
