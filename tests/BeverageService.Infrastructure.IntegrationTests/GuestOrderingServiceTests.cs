using System.IdentityModel.Tokens.Jwt;
using BeverageService.Api.Models;
using BeverageService.Api.Services;
using BeverageService.Domain;
using BeverageService.Infrastructure.Auditing;
using BeverageService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace BeverageService.Infrastructure.IntegrationTests;

[Collection(PostgreSqlCollection.Name)]
public sealed class GuestOrderingServiceTests
{
    private readonly PostgreSqlFixture _fixture;
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private readonly GuestTokenService _tokenService;

    public GuestOrderingServiceTests(PostgreSqlFixture fixture)
    {
        _fixture = fixture;
        _tokenService = CreateTokenService(_clock);
    }

    [Fact]
    public async Task ScanMenuAndOrderCreatesSessionAndSnapshotsDrinkDetails()
    {
        var table = Table.Create(NextTableNumber());
        var drink = Drink.Create("Sparkling water", 3.25m);
        var unavailableDrink = Drink.Create("Cola", 3.50m, isAvailable: false);
        await SaveAsync(table, drink, unavailableDrink);

        var service = CreateService();
        var accessToken = await service.AccessAsync(
            table.PublicCode.ToString("D"),
            CancellationToken.None);
        var access = ReadAccess(accessToken.AccessToken);
        var menu = await service.GetMenuAsync(access.TableId, CancellationToken.None);

        var menuItem = Assert.Single(menu, item => item.Id == drink.Id);
        Assert.Equal(drink.Id, menuItem.Id);
        Assert.Equal(drink.Name, menuItem.Name);
        Assert.Equal(drink.UnitPrice, menuItem.UnitPrice);
        Assert.DoesNotContain(menu, item => item.Id == unavailableDrink.Id);

        var submission = await service.SubmitOrderAsync(
            access,
            "1d99e62e-d2a8-4fe5-90e5-6140827c3e3a",
            [new GuestOrderItemRequest(drink.Id, 2)],
            CancellationToken.None);
        var orderResult = submission.Response;

        Assert.True(submission.Created);
        Assert.NotEqual(Guid.Empty, orderResult.SessionId);
        Assert.NotNull(orderResult.SessionToken);
        Assert.NotNull(orderResult.SessionTokenExpiresAt);
        var orderItem = Assert.Single(orderResult.Items);
        Assert.Equal(drink.Id, orderItem.DrinkId);
        Assert.Equal(drink.Name, orderItem.DrinkName);
        Assert.Equal(3.25m, orderItem.UnitPrice);
        Assert.Equal(2, orderItem.Quantity);

        var sessionAccess = ReadAccess(orderResult.SessionToken!);
        Assert.Equal(table.Id, sessionAccess.TableId);
        Assert.NotNull(sessionAccess.SessionId);

        await using var verifyContext = _fixture.CreateDbContext();
        var savedOrder = await verifyContext.Orders
            .Include(order => order.Items)
            .SingleAsync(order => order.Id == orderResult.OrderId);
        var savedSession = await verifyContext.TableSessions
            .SingleAsync(session => session.Id == orderResult.SessionId);
        Assert.Equal(TableSessionStatus.Active, savedSession.Status);
        Assert.Equal("Sparkling water", Assert.Single(savedOrder.Items).DrinkName);
    }

    [Fact]
    public async Task RepeatIdempotencyKeyReturnsTheOriginalOrder()
    {
        var table = Table.Create(NextTableNumber());
        var drink = Drink.Create("Water", 2m);
        await SaveAsync(table, drink);
        var service = CreateService();
        var access = ReadAccess(
            (await service.AccessAsync(
                table.PublicCode.ToString("D"),
                CancellationToken.None)).AccessToken);
        var request = new[] { new GuestOrderItemRequest(drink.Id, 1) };
        const string idempotencyKey = "3b1644ef-4bdb-40dd-a7dd-73d742be3e87";

        var firstOrder = await service.SubmitOrderAsync(
            access,
            idempotencyKey,
            request,
            CancellationToken.None);
        var repeatedSubmission = await service.SubmitOrderAsync(
            access,
            idempotencyKey,
            [],
            CancellationToken.None);
        var repeatedOrder = repeatedSubmission.Response;

        Assert.Equal(firstOrder.Response.OrderId, repeatedOrder.OrderId);
        Assert.Equal(firstOrder.Response.SessionToken, repeatedOrder.SessionToken);
        Assert.False(repeatedSubmission.Created);
        await using var verifyContext = _fixture.CreateDbContext();
        Assert.Equal(1, await verifyContext.Orders.CountAsync(order =>
            order.IdempotencyKey == idempotencyKey));
    }

    [Fact]
    public async Task UnavailableDrinkCannotCreateAnOrderOrSession()
    {
        var table = Table.Create(NextTableNumber());
        var drink = Drink.Create("Cola", 3.50m, isAvailable: false);
        await SaveAsync(table, drink);
        var service = CreateService();
        var access = ReadAccess(
            (await service.AccessAsync(
                table.PublicCode.ToString("D"),
                CancellationToken.None)).AccessToken);

        var exception = await Assert.ThrowsAsync<GuestRequestException>(() =>
            service.SubmitOrderAsync(
                access,
                "d07dc4b8-550e-4e16-a4cc-b029b9337b94",
                [new GuestOrderItemRequest(drink.Id, 1)],
                CancellationToken.None));

        Assert.Equal(StatusCodes.Status400BadRequest, exception.StatusCode);
        await using var verifyContext = _fixture.CreateDbContext();
        Assert.False(await verifyContext.TableSessions.AnyAsync(
            session => session.TableId == table.Id));
        Assert.False(await verifyContext.Orders.AnyAsync(
            order => order.IdempotencyKey == "d07dc4b8-550e-4e16-a4cc-b029b9337b94"));
    }

    [Fact]
    public async Task OldTableTokenCannotOpenAnOrderAfterSessionCloses()
    {
        var table = Table.Create(NextTableNumber());
        var drink = Drink.Create("Water", 2m);
        await SaveAsync(table, drink);
        var service = CreateService();
        var access = ReadAccess(
            (await service.AccessAsync(
                table.PublicCode.ToString("D"),
                CancellationToken.None)).AccessToken);

        var session = TableSession.Open(table.Id, _clock.GetUtcNow());
        session.Close(
            Guid.NewGuid(),
            _clock.GetUtcNow().AddSeconds(2),
            Array.Empty<Order>());
        await SaveAsync(session);
        _clock.Advance(TimeSpan.FromSeconds(3));

        var exception = await Assert.ThrowsAsync<GuestRequestException>(() =>
            service.SubmitOrderAsync(
                access,
                "a35f72b7-6394-412e-a680-0ac57f80cb76",
                [new GuestOrderItemRequest(drink.Id, 1)],
                CancellationToken.None));

        Assert.Equal(StatusCodes.Status401Unauthorized, exception.StatusCode);
        Assert.Contains("scan the QR code again", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ConcurrentFirstOrdersUseTheSameActiveSession()
    {
        var table = Table.Create(NextTableNumber());
        var drink = Drink.Create("Water", 2m);
        await SaveAsync(table, drink);
        var scan = await CreateService().AccessAsync(
            table.PublicCode.ToString("D"),
            CancellationToken.None);
        var access = ReadAccess(scan.AccessToken);
        var request = new[] { new GuestOrderItemRequest(drink.Id, 1) };

        var results = await Task.WhenAll(
            SubmitWithNewContextAsync(access, "10000000-0000-0000-0000-000000000001", request),
            SubmitWithNewContextAsync(access, "10000000-0000-0000-0000-000000000002", request));

        Assert.Equal(results[0].Response.SessionId, results[1].Response.SessionId);
        await using var verifyContext = _fixture.CreateDbContext();
        Assert.Equal(2, await verifyContext.Orders.CountAsync(
            order => order.TableSessionId == results[0].Response.SessionId));
        Assert.Equal(
            1,
            await verifyContext.TableSessions.CountAsync(session =>
                session.TableId == table.Id && session.Status == TableSessionStatus.Active));
    }

    [Fact]
    public async Task ConcurrentRequestsWithTheSameKeyReturnOneOrder()
    {
        var table = Table.Create(NextTableNumber());
        var drink = Drink.Create("Water", 2m);
        await SaveAsync(table, drink);
        var scan = await CreateService().AccessAsync(
            table.PublicCode.ToString("D"),
            CancellationToken.None);
        var access = ReadAccess(scan.AccessToken);
        var request = new[] { new GuestOrderItemRequest(drink.Id, 1) };
        const string idempotencyKey = "20000000-0000-0000-0000-000000000001";

        var results = await Task.WhenAll(
            SubmitWithNewContextAsync(access, idempotencyKey, request),
            SubmitWithNewContextAsync(access, idempotencyKey, request));

        Assert.Equal(results[0].Response.OrderId, results[1].Response.OrderId);
        Assert.Equal(results[0].Response.SessionToken, results[1].Response.SessionToken);
        await using var verifyContext = _fixture.CreateDbContext();
        Assert.Equal(
            1,
            await verifyContext.Orders.CountAsync(order =>
                order.IdempotencyKey == idempotencyKey));
    }

    private GuestOrderingService CreateService()
    {
        var dbContext = _fixture.CreateDbContext();
        return new GuestOrderingService(
            dbContext,
            _tokenService,
            new AuditTrailWriter(dbContext, _clock),
            _clock,
            NullLogger<GuestOrderingService>.Instance,
            new RowLocks(dbContext, Options.Create(new RowLockOptions())),
            new NoOpStaffNotifier());
    }

    private async Task<GuestOrderSubmission> SubmitWithNewContextAsync(
        GuestTokenAccess access,
        string idempotencyKey,
        IReadOnlyCollection<GuestOrderItemRequest?> request)
    {
        var service = CreateService();
        return await service.SubmitOrderAsync(
            access,
            idempotencyKey,
            request,
            CancellationToken.None);
    }

    private async Task SaveAsync(params object[] entities)
    {
        await using var dbContext = _fixture.CreateDbContext();
        dbContext.AddRange(entities);
        await dbContext.SaveChangesAsync();
    }

    private GuestTokenAccess ReadAccess(string token)
    {
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        var principal = new System.Security.Claims.ClaimsPrincipal(
            new System.Security.Claims.ClaimsIdentity(jwt.Claims));

        Assert.True(GuestTokenService.TryGetAccess(principal, out var access));
        return access!;
    }

    private static GuestTokenService CreateTokenService(FakeTimeProvider clock)
    {
        return new GuestTokenService(
            Options.Create(new GuestTokenOptions
            {
                SigningKey = Convert.ToBase64String(new byte[32]),
                PreOrderTokenMinutes = 15,
                SessionTokenHours = 12
            }),
            clock);
    }

    private static int NextTableNumber()
    {
        return Random.Shared.Next(1, int.MaxValue);
    }
}
