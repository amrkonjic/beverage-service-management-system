using BeverageService.Api.Models;
using BeverageService.Domain;
using BeverageService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BeverageService.Api.Services;

public sealed class GuestOrderingService(
    BsmsDbContext dbContext,
    GuestTokenService tokenService)
{
    public async Task<GuestAccessResponse> AccessAsync(
        string tableCode,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(tableCode, out var publicCode))
        {
            throw GuestRequestException.NotFound("The QR code does not identify a table.");
        }

        var table = await dbContext.Tables
            .AsNoTracking()
            .SingleOrDefaultAsync(table => table.PublicCode == publicCode, cancellationToken);

        if (table is null)
        {
            throw GuestRequestException.NotFound("The QR code does not identify a table.");
        }

        var token = tokenService.Issue(table.Id);
        return new GuestAccessResponse(token.AccessToken, token.ExpiresAt, table.Number);
    }

    public async Task<IReadOnlyCollection<MenuDrinkResponse>> GetMenuAsync(
        Guid tableId,
        CancellationToken cancellationToken)
    {
        var tableExists = await dbContext.Tables
            .AnyAsync(table => table.Id == tableId, cancellationToken);
        if (!tableExists)
        {
            throw GuestRequestException.NotFound("The table no longer exists.");
        }

        return await dbContext.Drinks
            .AsNoTracking()
            .Where(drink => drink.IsAvailable)
            .OrderBy(drink => drink.Name)
            .Select(drink => new MenuDrinkResponse(
                drink.Id,
                drink.Name,
                drink.UnitPrice))
            .ToArrayAsync(cancellationToken);
    }

    public async Task<GuestOrderResponse> SubmitOrderAsync(
        GuestTokenAccess access,
        string? idempotencyKey,
        GuestOrderRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            throw GuestRequestException.BadRequest("The Idempotency-Key header is required.");
        }

        var previousOrder = await dbContext.Orders
            .Include(order => order.Items)
            .SingleOrDefaultAsync(
                order => order.IdempotencyKey == idempotencyKey,
                cancellationToken);
        if (previousOrder is not null)
        {
            return await ReturnPreviousOrderAsync(previousOrder, access.TableId, cancellationToken);
        }

        var orderItems = await CreateOrderItemsAsync(request, cancellationToken);
        var session = await FindSessionForOrderAsync(access, cancellationToken);
        var createdSession = session is null;
        session ??= TableSession.Open(access.TableId, DateTimeOffset.UtcNow);

        var order = Order.Create(session.Id, idempotencyKey, orderItems);
        if (createdSession)
        {
            dbContext.TableSessions.Add(session);
        }

        dbContext.Orders.Add(order);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
            when (HasUniqueViolation(exception, DatabaseIndexNames.OrderIdempotencyKey))
        {
            dbContext.ChangeTracker.Clear();
            return await ReturnConcurrentOrderAsync(
                idempotencyKey,
                access.TableId,
                exception,
                cancellationToken);
        }
        catch (DbUpdateException exception)
            when (createdSession
                && HasUniqueViolation(exception, DatabaseIndexNames.ActiveTableSessionTableId))
        {
            dbContext.ChangeTracker.Clear();
            session = await dbContext.TableSessions.SingleOrDefaultAsync(
                candidate => candidate.TableId == access.TableId
                    && candidate.Status == TableSessionStatus.Active,
                cancellationToken);
            if (session is null)
            {
                throw new InvalidOperationException(
                    "A concurrent session was expected but could not be found.",
                    exception);
            }

            order = Order.Create(session.Id, idempotencyKey, orderItems);
            dbContext.Orders.Add(order);
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException retryException)
                when (HasUniqueViolation(retryException, DatabaseIndexNames.OrderIdempotencyKey))
            {
                dbContext.ChangeTracker.Clear();
                return await ReturnConcurrentOrderAsync(
                    idempotencyKey,
                    access.TableId,
                    retryException,
                    cancellationToken);
            }
        }

        return CreateOrderResponse(order, session, issueSessionToken: true);
    }

    private async Task<IReadOnlyCollection<OrderItem>> CreateOrderItemsAsync(
        GuestOrderRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Items is null || request.Items.Count == 0)
        {
            throw GuestRequestException.BadRequest("An order must contain at least one drink.");
        }

        if (request.Items.Any(item => item is null))
        {
            throw GuestRequestException.BadRequest("Order items cannot be null.");
        }

        if (request.Items.Any(item => item.DrinkId == Guid.Empty || item.Quantity < 1))
        {
            throw GuestRequestException.BadRequest(
                "Each order item must have a drink ID and a quantity of at least one.");
        }

        if (request.Items.Select(item => item.DrinkId).Distinct().Count() != request.Items.Count)
        {
            throw GuestRequestException.BadRequest(
                "A drink can appear only once; use its quantity for multiple units.");
        }

        var drinkIds = request.Items.Select(item => item.DrinkId).ToArray();
        var drinks = await dbContext.Drinks
            .Where(drink => drinkIds.Contains(drink.Id))
            .ToDictionaryAsync(drink => drink.Id, cancellationToken);

        var items = new List<OrderItem>(request.Items.Count);
        foreach (var requestedItem in request.Items)
        {
            if (!drinks.TryGetValue(requestedItem.DrinkId, out var drink))
            {
                throw GuestRequestException.BadRequest(
                    $"Drink '{requestedItem.DrinkId}' does not exist.");
            }

            if (!drink.IsAvailable)
            {
                throw GuestRequestException.Conflict(
                    $"Drink '{drink.Name}' is no longer available.");
            }

            items.Add(OrderItem.Create(
                drink.Id,
                drink.Name,
                drink.UnitPrice,
                requestedItem.Quantity));
        }

        return items;
    }

    private async Task<TableSession?> FindSessionForOrderAsync(
        GuestTokenAccess access,
        CancellationToken cancellationToken)
    {
        if (access.SessionId.HasValue)
        {
            var session = await dbContext.TableSessions.SingleOrDefaultAsync(
                candidate => candidate.Id == access.SessionId.Value
                    && candidate.TableId == access.TableId,
                cancellationToken);

            if (session is null || !session.AcceptsNewOrders)
            {
                throw GuestRequestException.Conflict(
                    "The guest token is not bound to an active session for this table.");
            }

            return session;
        }

        var latestClosedAt = await dbContext.TableSessions
            .Where(session => session.TableId == access.TableId
                && session.Status == TableSessionStatus.Closed)
            .MaxAsync(session => (DateTimeOffset?)session.ClosedAt, cancellationToken);
        if (latestClosedAt.HasValue && access.IssuedAt < latestClosedAt.Value)
        {
            throw GuestRequestException.Conflict(
                "This QR token was issued before the previous session closed. Scan the QR code again.");
        }

        return await dbContext.TableSessions.SingleOrDefaultAsync(
            session => session.TableId == access.TableId
                && session.Status == TableSessionStatus.Active,
            cancellationToken);
    }

    private async Task<GuestOrderResponse> ReturnPreviousOrderAsync(
        Order order,
        Guid tableId,
        CancellationToken cancellationToken)
    {
        var session = await dbContext.TableSessions.SingleAsync(
            candidate => candidate.Id == order.TableSessionId,
            cancellationToken);
        if (session.TableId != tableId)
        {
            throw GuestRequestException.Conflict(
                "The Idempotency-Key has already been used for another table.");
        }

        return CreateOrderResponse(
            order,
            session,
            issueSessionToken: session.AcceptsNewOrders);
    }

    private async Task<GuestOrderResponse> ReturnConcurrentOrderAsync(
        string idempotencyKey,
        Guid tableId,
        DbUpdateException originalException,
        CancellationToken cancellationToken)
    {
        var order = await dbContext.Orders
            .Include(candidate => candidate.Items)
            .SingleOrDefaultAsync(
                candidate => candidate.IdempotencyKey == idempotencyKey,
                cancellationToken);
        if (order is null)
        {
            throw new InvalidOperationException(
                "A concurrent order with this idempotency key could not be found.",
                originalException);
        }

        return await ReturnPreviousOrderAsync(order, tableId, cancellationToken);
    }

    private GuestOrderResponse CreateOrderResponse(
        Order order,
        TableSession session,
        bool issueSessionToken)
    {
        var sessionToken = issueSessionToken
            ? tokenService.IssueSessionToken(session.TableId, session.Id, order.CreatedAt)
            : null;

        return new GuestOrderResponse(
            order.Id,
            session.Id,
            order.Status.ToString(),
            order.Items.Select(item => new GuestOrderItemResponse(
                item.DrinkId,
                item.DrinkName,
                item.UnitPrice,
                item.Quantity)).ToArray(),
            sessionToken?.AccessToken,
            sessionToken?.ExpiresAt);
    }

    private static bool HasUniqueViolation(DbUpdateException exception, string indexName)
    {
        return exception.InnerException is PostgresException postgresException
            && postgresException.SqlState == PostgresErrorCodes.UniqueViolation
            && postgresException.ConstraintName == indexName;
    }
}
