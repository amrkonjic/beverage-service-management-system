using BeverageService.Api.Models;
using BeverageService.Domain;
using BeverageService.Infrastructure.Auditing;
using BeverageService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BeverageService.Api.Services;

public sealed class WaiterWorkflowService(
    BsmsDbContext dbContext,
    AuditTrailWriter auditTrailWriter,
    RowLocks rowLocks,
    ILogger<WaiterWorkflowService> logger,
    IStaffNotifier staffNotifier)
{
    public const string AuthorizationPolicy = "Waiter";

    private const string RefreshOrderMessage =
        "The order changed while you were acting. Refresh the order list and try again.";

    public async Task<WaiterOrdersResponse> GetOrdersAsync(
        Guid waiterId,
        CancellationToken cancellationToken)
    {
        var assignedTableIds = await dbContext.Tables
            .AsNoTracking()
            .Where(table => table.AssignedWaiterId == waiterId)
            .Select(table => table.Id)
            .ToArrayAsync(cancellationToken);

        var incomingOrders = await dbContext.Orders
            .AsNoTracking()
            .Include(order => order.Items)
            .Where(order => order.Status == OrderStatus.New
                && dbContext.TableSessions.Any(session =>
                    session.Id == order.TableSessionId
                    && assignedTableIds.Contains(session.TableId)))
            .OrderBy(order => order.CreatedAt)
            .ToArrayAsync(cancellationToken);
        var inProgressOrders = await dbContext.Orders
            .AsNoTracking()
            .Include(order => order.Items)
            .Where(order => order.Status == OrderStatus.InProgress
                && order.ClaimedByWaiterId == waiterId)
            .OrderBy(order => order.CreatedAt)
            .ToArrayAsync(cancellationToken);

        var sessionIds = incomingOrders.Concat(inProgressOrders)
            .Select(order => order.TableSessionId)
            .Distinct()
            .ToArray();
        var tableNumbersBySessionId = sessionIds.Length == 0
            ? new Dictionary<Guid, int>()
            : await (
                from session in dbContext.TableSessions.AsNoTracking()
                join table in dbContext.Tables.AsNoTracking()
                    on session.TableId equals table.Id
                where sessionIds.Contains(session.Id)
                select new { session.Id, table.Number })
                .ToDictionaryAsync(row => row.Id, row => row.Number, cancellationToken);

        return new WaiterOrdersResponse(
            incomingOrders.Select(order => ToWaiterOrder(
                order,
                tableNumbersBySessionId[order.TableSessionId],
                "Received")).ToArray(),
            inProgressOrders.Select(order => ToWaiterOrder(
                order,
                tableNumbersBySessionId[order.TableSessionId],
                nameof(OrderStatus.InProgress))).ToArray());
    }

    public async Task<IReadOnlyCollection<WaiterTableResponse>> GetTablesAsync(
        Guid waiterId,
        CancellationToken cancellationToken)
    {
        var tables = await dbContext.Tables
            .AsNoTracking()
            .Where(table => table.AssignedWaiterId == waiterId)
            .OrderBy(table => table.Number)
            .ToArrayAsync(cancellationToken);
        var tableIds = tables.Select(table => table.Id).ToArray();
        var activeSessions = await dbContext.TableSessions
            .AsNoTracking()
            .Where(session => tableIds.Contains(session.TableId)
                && session.Status == TableSessionStatus.Active)
            .ToArrayAsync(cancellationToken);
        var activeSessionIds = activeSessions.Select(session => session.Id).ToArray();
        var orderCounts = activeSessionIds.Length == 0
            ? new Dictionary<Guid, (int Undelivered, int PendingIntervention)>()
            : await dbContext.Orders
                .AsNoTracking()
                .Where(order => activeSessionIds.Contains(order.TableSessionId))
                .GroupBy(order => order.TableSessionId)
                .Select(group => new
                {
                    SessionId = group.Key,
                    Undelivered = group.Count(order => order.Status != OrderStatus.Delivered),
                    PendingIntervention = group.Count(order =>
                        order.InterventionStatus == InterventionStatus.Pending)
                })
                .ToDictionaryAsync(
                    row => row.SessionId,
                    row => (row.Undelivered, row.PendingIntervention),
                    cancellationToken);
        var sessionsByTableId = activeSessions.ToDictionary(session => session.TableId);

        return tables.Select(table =>
        {
            sessionsByTableId.TryGetValue(table.Id, out var session);
            var counts = session is not null && orderCounts.TryGetValue(session.Id, out var foundCounts)
                ? foundCounts
                : (Undelivered: 0, PendingIntervention: 0);

            return new WaiterTableResponse(
                table.Id,
                table.Number,
                session?.Id,
                session?.OpenedAt,
                counts.Undelivered,
                counts.PendingIntervention);
        }).ToArray();
    }

    public async Task<WaiterOrderActionResponse> TakeOrderAsync(
        Guid orderId,
        Guid waiterId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await rowLocks.BeginTransactionAsync(cancellationToken);
        try
        {
            var tableIdForLock = await (
                from candidate in dbContext.Orders.AsNoTracking()
                join session in dbContext.TableSessions.AsNoTracking()
                    on candidate.TableSessionId equals session.Id
                where candidate.Id == orderId
                select (Guid?)session.TableId)
                .SingleOrDefaultAsync(cancellationToken);
            if (tableIdForLock is null)
            {
                throw WaiterRequestException.NotFound("The order does not exist.");
            }

            await rowLocks.LockTableForShareAsync(tableIdForLock.Value, cancellationToken);
            dbContext.ChangeTracker.Clear();

            var order = await dbContext.Orders
                .SingleOrDefaultAsync(candidate => candidate.Id == orderId, cancellationToken);
            if (order is null)
            {
                throw WaiterRequestException.NotFound("The order does not exist.");
            }

            var tableId = await GetTableIdAsync(order.TableSessionId, cancellationToken);
            var table = await dbContext.Tables
                .SingleOrDefaultAsync(candidate => candidate.Id == tableId, cancellationToken);
            if (table is null)
            {
                throw WaiterRequestException.NotFound("The table for this order does not exist.");
            }

            if (table.AssignedWaiterId != waiterId)
            {
                throw WaiterRequestException.Forbidden(
                    "This table is not assigned to the current waiter.");
            }

            try
            {
                order.Claim(waiterId);
            }
            catch (InvalidOperationException exception)
            {
                throw WaiterRequestException.Conflict(exception.Message);
            }

            auditTrailWriter.Add(
                waiterId,
                nameof(Order),
                order.Id,
                tableId,
                AuditActions.OrderTaken);
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                throw WaiterRequestException.Conflict(RefreshOrderMessage);
            }

            await transaction.CommitAsync(cancellationToken);
            await staffNotifier.NotifySafelyAsync(
                logger,
                "changed",
                [table.AssignedWaiterId]);
            return new WaiterOrderActionResponse(
                order.Id,
                nameof(OrderStatus.InProgress),
                order.ClaimedByWaiterId,
                order.ClaimedAt,
                Outcome: null);
        }
        catch (PostgresException exception) when (RowLocks.IsLockTimeout(exception))
        {
            throw WaiterRequestException.Conflict(
                "The table is being changed by another request. Refresh the order list and try again.");
        }
    }

    public async Task<WaiterOrderActionResponse> DeliverOrderAsync(
        Guid orderId,
        Guid waiterId,
        string outcome,
        CancellationToken cancellationToken)
    {
        var deliveryOutcome = outcome switch
        {
            "ok" => DeliveryOutcome.WithoutIssue,
            "issue" => DeliveryOutcome.WithIssue,
            _ => throw WaiterRequestException.BadRequest(
                "Outcome must be either 'ok' or 'issue'.")
        };

        var order = await dbContext.Orders
            .SingleOrDefaultAsync(candidate => candidate.Id == orderId, cancellationToken);
        if (order is null)
        {
            throw WaiterRequestException.NotFound("The order does not exist.");
        }

        if (order.Status == OrderStatus.New)
        {
            throw WaiterRequestException.Conflict(
                "The order must be taken before it can be delivered.");
        }

        if (order.ClaimedByWaiterId != waiterId)
        {
            throw WaiterRequestException.Forbidden(
                "Only the waiter who took this order can deliver it.");
        }

        var tableId = await GetTableIdAsync(order.TableSessionId, cancellationToken);
        var assignedWaiterId = await dbContext.Tables
            .Where(table => table.Id == tableId)
            .Select(table => table.AssignedWaiterId)
            .SingleAsync(cancellationToken);
        try
        {
            order.MarkDelivered(deliveryOutcome);
        }
        catch (InvalidOperationException exception)
        {
            throw WaiterRequestException.Conflict(exception.Message);
        }

        auditTrailWriter.Add(
            waiterId,
            nameof(Order),
            order.Id,
            tableId,
            AuditActions.OrderDelivered,
            $"outcome={outcome}");
        if (deliveryOutcome == DeliveryOutcome.WithIssue)
        {
            auditTrailWriter.Add(
                waiterId,
                nameof(Order),
                order.Id,
                tableId,
                AuditActions.InterventionRequested,
                "An issue was reported during delivery.");
        }

        await SaveOrderChangeAsync(cancellationToken);
        await staffNotifier.NotifySafelyAsync(logger, "changed", [assignedWaiterId]);
        return new WaiterOrderActionResponse(
            order.Id,
            nameof(OrderStatus.Delivered),
            order.ClaimedByWaiterId,
            order.ClaimedAt,
            outcome);
    }

    private async Task<Guid> GetTableIdAsync(
        Guid tableSessionId,
        CancellationToken cancellationToken)
    {
        return await dbContext.TableSessions
            .Where(session => session.Id == tableSessionId)
            .Select(session => session.TableId)
            .SingleAsync(cancellationToken);
    }

    private async Task SaveOrderChangeAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw WaiterRequestException.Conflict(RefreshOrderMessage);
        }
    }

    private static WaiterOrderResponse ToWaiterOrder(
        Order order,
        int tableNumber,
        string status)
    {
        return new WaiterOrderResponse(
            order.Id,
            tableNumber,
            order.CreatedAt,
            order.ClaimedAt,
            status,
            order.Items.Select(item => new WaiterOrderItemResponse(
                item.DrinkName,
                item.Quantity)).ToArray());
    }
}
