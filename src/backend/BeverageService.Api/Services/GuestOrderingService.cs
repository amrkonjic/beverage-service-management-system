using BeverageService.Api.Models;
using BeverageService.Domain;
using BeverageService.Infrastructure.Auditing;
using BeverageService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BeverageService.Api.Services;

public sealed class GuestOrderingService(
    BsmsDbContext dbContext,
    GuestTokenService tokenService,
    AuditTrailWriter auditTrailWriter,
    TimeProvider timeProvider,
    ILogger<GuestOrderingService> logger,
    RowLocks rowLocks,
    IStaffNotifier staffNotifier)
{
    private const int MaximumQuantityPerDrink = 20;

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

    public async Task<GuestOrderSubmission> SubmitOrderAsync(
        GuestTokenAccess access,
        string? idempotencyKey,
        IReadOnlyCollection<GuestOrderItemRequest?>? requestedItems,
        CancellationToken cancellationToken)
    {
        await using var transaction = await rowLocks.BeginTransactionAsync(cancellationToken);
        try
        {
            var session = await ValidateAccessAndFindActiveSessionAsync(access, cancellationToken);

            if (!Guid.TryParse(idempotencyKey, out var parsedIdempotencyKey))
            {
                throw GuestRequestException.BadRequest(
                    "The Idempotency-Key header must contain a UUID.");
            }

            idempotencyKey = parsedIdempotencyKey.ToString("D");
            var previousOrder = await FindOrderByIdempotencyKeyAsync(
                idempotencyKey,
                cancellationToken);
            if (previousOrder is not null)
            {
                var previousSubmission = await ReturnPreviousOrderAsync(
                    previousOrder,
                    access.TableId,
                    cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return previousSubmission;
            }

            var orderItems = await CreateOrderItemsAsync(requestedItems, cancellationToken);
            var createdSession = session is null;
            session ??= TableSession.Open(access.TableId, timeProvider.GetUtcNow());

            var order = Order.Create(session.Id, idempotencyKey, orderItems);
            if (createdSession)
            {
                dbContext.TableSessions.Add(session);
            }

            dbContext.Orders.Add(order);
            AddOrderAuditEntries(order, session, createdSession);

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception)
                when (HasUniqueViolation(exception, DatabaseIndexNames.OrderIdempotencyKey))
            {
                await transaction.RollbackAsync(cancellationToken);
                dbContext.ChangeTracker.Clear();
                logger.LogInformation(
                    "A concurrent order already used idempotency key {IdempotencyKey}. Returning the existing order.",
                    idempotencyKey);
                return await ReturnConcurrentOrderAsync(
                    idempotencyKey,
                    access.TableId,
                    cancellationToken);
            }
            catch (DbUpdateException exception)
                when (createdSession
                    && HasUniqueViolation(exception, DatabaseIndexNames.ActiveTableSessionTableId))
            {
                await transaction.RollbackAsync(cancellationToken);
                logger.LogInformation(
                    "Another request opened a session for table {TableId}. Retrying the order in that session.",
                    access.TableId);
                dbContext.ChangeTracker.Clear();
                return await RetryOrderInActiveSessionAsync(
                    access,
                    idempotencyKey,
                    orderItems,
                    cancellationToken);
            }

            var assignedWaiterId = await GetAssignedWaiterIdAsync(
                access.TableId,
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            await staffNotifier.NotifySafelyAsync(
                logger,
                "orderSubmitted",
                [assignedWaiterId]);
            return CreateOrderResponse(order, session);
        }
        catch (PostgresException exception) when (RowLocks.IsLockTimeout(exception))
        {
            throw GuestRequestException.Conflict(
                "The table session is being changed by another request. Please try again.");
        }
    }

    private async Task<GuestOrderSubmission> RetryOrderInActiveSessionAsync(
        GuestTokenAccess access,
        string idempotencyKey,
        IReadOnlyCollection<OrderItem> orderItems,
        CancellationToken cancellationToken)
    {
        await using var retryTransaction = await rowLocks.BeginTransactionAsync(cancellationToken);
        var activeSessionId = await dbContext.TableSessions
            .AsNoTracking()
            .Where(session => session.TableId == access.TableId
                && session.Status == TableSessionStatus.Active)
            .Select(session => (Guid?)session.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (activeSessionId is null)
        {
            throw GuestRequestException.Conflict(
                "The order could not be saved because the table changed concurrently. Please try again.");
        }

        await rowLocks.LockSessionForShareAsync(activeSessionId.Value, cancellationToken);
        dbContext.ChangeTracker.Clear();
        var session = await dbContext.TableSessions.SingleOrDefaultAsync(
            candidate => candidate.Id == activeSessionId.Value
                && candidate.TableId == access.TableId
                && candidate.Status == TableSessionStatus.Active,
            cancellationToken);
        if (session is null)
        {
            throw GuestRequestException.Unauthorized(
                "This guest session is no longer active. Please scan the QR code again.");
        }

        var order = Order.Create(session.Id, idempotencyKey, orderItems);
        dbContext.Orders.Add(order);
        AddOrderAuditEntries(order, session, createdSession: false);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException retryException)
        {
            await retryTransaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            if (HasUniqueViolation(retryException, DatabaseIndexNames.OrderIdempotencyKey))
            {
                logger.LogInformation(
                    "A concurrent order used idempotency key {IdempotencyKey} during the session retry. Returning the existing order.",
                    idempotencyKey);
                return await ReturnConcurrentOrderAsync(
                    idempotencyKey,
                    access.TableId,
                    cancellationToken);
            }

            logger.LogInformation(
                retryException,
                "The order retry for table {TableId} failed because of a concurrent database change.",
                access.TableId);
            throw GuestRequestException.Conflict(
                "The order could not be saved because the table changed concurrently. Please try again.");
        }

        var assignedWaiterId = await GetAssignedWaiterIdAsync(
            access.TableId,
            cancellationToken);
        await retryTransaction.CommitAsync(cancellationToken);
        await staffNotifier.NotifySafelyAsync(
            logger,
            "orderSubmitted",
            [assignedWaiterId]);
        return CreateOrderResponse(order, session);
    }

    private Task<Guid?> GetAssignedWaiterIdAsync(
        Guid tableId,
        CancellationToken cancellationToken)
    {
        return dbContext.Tables
            .Where(table => table.Id == tableId)
            .Select(table => table.AssignedWaiterId)
            .SingleAsync(cancellationToken);
    }

    private void AddOrderAuditEntries(Order order, TableSession session, bool createdSession)
    {
        if (createdSession)
        {
            auditTrailWriter.Add(
                actorEmployeeId: null,
                entityType: nameof(TableSession),
                entityId: session.Id,
                tableId: session.TableId,
                action: AuditActions.SessionOpened);
        }

        auditTrailWriter.Add(
            actorEmployeeId: null,
            entityType: nameof(Order),
            entityId: order.Id,
            tableId: session.TableId,
            action: AuditActions.OrderSubmitted);
    }

    private async Task<IReadOnlyCollection<OrderItem>> CreateOrderItemsAsync(
        IReadOnlyCollection<GuestOrderItemRequest?>? requestedItems,
        CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        if (requestedItems is null || requestedItems.Count == 0)
        {
            errors.Add("An order must contain at least one drink.");
            throw GuestRequestException.BadRequest("The order items are invalid.", errors);
        }

        var nonNullItems = requestedItems.Where(item => item is not null).ToArray();
        if (nonNullItems.Length != requestedItems.Count)
        {
            errors.Add("Order items cannot be null.");
        }

        foreach (var item in nonNullItems)
        {
            if (item!.DrinkId == Guid.Empty)
            {
                errors.Add("Each order item must include a valid drink ID.");
            }

            if (item.Quantity < 1 || item.Quantity > MaximumQuantityPerDrink)
            {
                errors.Add(
                    $"Quantity for drink '{item.DrinkId}' must be between 1 and {MaximumQuantityPerDrink}.");
            }
        }

        var duplicateDrinkIds = nonNullItems
            .GroupBy(item => item!.DrinkId)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToArray();
        foreach (var drinkId in duplicateDrinkIds)
        {
            errors.Add(
                $"Drink '{drinkId}' appears more than once. Use its quantity instead.");
        }

        var drinkIds = nonNullItems
            .Where(item => item!.DrinkId != Guid.Empty)
            .Select(item => item!.DrinkId)
            .Distinct()
            .ToArray();
        var drinks = await dbContext.Drinks
            .Where(drink => drinkIds.Contains(drink.Id))
            .ToDictionaryAsync(drink => drink.Id, cancellationToken);

        foreach (var drinkId in drinkIds)
        {
            if (!drinks.TryGetValue(drinkId, out var drink))
            {
                errors.Add($"Drink '{drinkId}' does not exist.");
            }
            else if (!drink.IsAvailable)
            {
                errors.Add($"Drink '{drink.Name}' is no longer available.");
            }
        }

        if (errors.Count > 0)
        {
            throw GuestRequestException.BadRequest("The order items are invalid.", errors);
        }

        var items = new List<OrderItem>(nonNullItems.Length);
        foreach (var requestedItem in nonNullItems)
        {
            var drink = drinks[requestedItem!.DrinkId];
            items.Add(OrderItem.Create(
                drink.Id,
                drink.Name,
                drink.UnitPrice,
                requestedItem.Quantity));
        }

        return items;
    }

    private async Task<TableSession?> ValidateAccessAndFindActiveSessionAsync(
        GuestTokenAccess access,
        CancellationToken cancellationToken)
    {
        if (access.SessionId.HasValue)
        {
            await rowLocks.LockSessionForShareAsync(
                access.SessionId.Value,
                cancellationToken);
            dbContext.ChangeTracker.Clear();
            var session = await dbContext.TableSessions.SingleOrDefaultAsync(
                candidate => candidate.Id == access.SessionId.Value
                    && candidate.TableId == access.TableId,
                cancellationToken);

            if (session is null || !session.AcceptsNewOrders)
            {
                throw GuestRequestException.Unauthorized(
                    "This guest session is no longer active. Please scan the QR code again.");
            }

            return session;
        }

        await EnsurePreOrderTokenIsCurrentAsync(access, cancellationToken);
        var activeSessionId = await dbContext.TableSessions
            .AsNoTracking()
            .Where(session => session.TableId == access.TableId
                && session.Status == TableSessionStatus.Active)
            .Select(session => (Guid?)session.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (activeSessionId is null)
        {
            return null;
        }

        await rowLocks.LockSessionForShareAsync(activeSessionId.Value, cancellationToken);
        dbContext.ChangeTracker.Clear();
        await EnsurePreOrderTokenIsCurrentAsync(access, cancellationToken);
        var activeSession = await dbContext.TableSessions.SingleOrDefaultAsync(
            session => session.Id == activeSessionId.Value
                && session.TableId == access.TableId
                && session.Status == TableSessionStatus.Active,
            cancellationToken);
        if (activeSession is null)
        {
            throw GuestRequestException.Unauthorized(
                "This guest session is no longer active. Please scan the QR code again.");
        }

        return activeSession;
    }

    private async Task EnsurePreOrderTokenIsCurrentAsync(
        GuestTokenAccess access,
        CancellationToken cancellationToken)
    {
        var latestClosedAt = await dbContext.TableSessions
            .Where(session => session.TableId == access.TableId
                && session.Status == TableSessionStatus.Closed)
            .MaxAsync(session => (DateTimeOffset?)session.ClosedAt, cancellationToken);
        if (latestClosedAt.HasValue
            && access.IssuedAt.ToUnixTimeSeconds() <= latestClosedAt.Value.ToUnixTimeSeconds())
        {
            throw GuestRequestException.Unauthorized(
                "This QR token predates the previous session closure. Please scan the QR code again.");
        }
    }

    private async Task<GuestOrderSubmission> ReturnPreviousOrderAsync(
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

        return CreateOrderResponse(order, session) with { Created = false };
    }

    private async Task<GuestOrderSubmission> ReturnConcurrentOrderAsync(
        string idempotencyKey,
        Guid tableId,
        CancellationToken cancellationToken)
    {
        var order = await dbContext.Orders
            .Include(candidate => candidate.Items)
            .SingleOrDefaultAsync(
                candidate => candidate.IdempotencyKey == idempotencyKey,
                cancellationToken);
        if (order is null)
        {
            throw GuestRequestException.Conflict(
                "The order could not be saved because another request changed the table. Please try again.");
        }

        return await ReturnPreviousOrderAsync(order, tableId, cancellationToken);
    }

    private GuestOrderSubmission CreateOrderResponse(Order order, TableSession session)
    {
        var sessionToken = tokenService.IssueSessionToken(session.TableId, session.Id);

        return new GuestOrderSubmission(
            new GuestOrderResponse(
                order.Id,
                session.Id,
                order.Status.ToString(),
                order.Items.Select(item => new GuestOrderItemResponse(
                    item.DrinkId,
                    item.DrinkName,
                    item.UnitPrice,
                    item.Quantity)).ToArray(),
                sessionToken.AccessToken,
                sessionToken.ExpiresAt),
            Created: true);
    }

    private Task<Order?> FindOrderByIdempotencyKeyAsync(
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        return dbContext.Orders
            .Include(order => order.Items)
            .SingleOrDefaultAsync(
                order => order.IdempotencyKey == idempotencyKey,
                cancellationToken);
    }

    private static bool HasUniqueViolation(DbUpdateException exception, string indexName)
    {
        return exception.InnerException is PostgresException postgresException
            && postgresException.SqlState == PostgresErrorCodes.UniqueViolation
            && postgresException.ConstraintName == indexName;
    }
}

public sealed record GuestOrderSubmission(GuestOrderResponse Response, bool Created);
