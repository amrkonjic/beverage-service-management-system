using BeverageService.Api.Models;
using BeverageService.Domain;
using BeverageService.Infrastructure.Auditing;
using BeverageService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BeverageService.Api.Services;

public sealed class ManagerOperationsService(
    BsmsDbContext dbContext,
    AuditTrailWriter auditTrailWriter,
    TimeProvider timeProvider,
    RowLocks rowLocks,
    ILogger<ManagerOperationsService> logger,
    IStaffNotifier staffNotifier)
{
    private const string RefreshScheduleMessage =
        "The schedule changed while you were acting. Refresh the view and try again.";

    public async Task<IReadOnlyCollection<ManagerTableAssignmentResponse>> AssignTablesAsync(
        Guid managerId,
        ManagerTableAssignmentRequest request,
        CancellationToken cancellationToken)
    {
        if (request.WaiterId == Guid.Empty)
        {
            throw WorkflowRequestException.BadRequest("A valid waiterId is required.");
        }

        if (request.TableIds is null || request.TableIds.Count == 0)
        {
            throw WorkflowRequestException.BadRequest("At least one tableId is required.");
        }

        var duplicateTableIds = request.TableIds
            .GroupBy(tableId => tableId)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToArray();
        if (duplicateTableIds.Length > 0)
        {
            throw WorkflowRequestException.BadRequest(
                "The tableIds list cannot contain duplicates.",
                new Dictionary<string, object?>
                {
                    ["duplicateTableIds"] = duplicateTableIds
                });
        }

        var tableIds = request.TableIds.ToArray();
        await using var transaction = await rowLocks.BeginTransactionAsync(cancellationToken);
        try
        {
            await rowLocks.LockTablesForUpdateAsync(tableIds, cancellationToken);
            dbContext.ChangeTracker.Clear();

        var waiterRoles = await (
            from employee in dbContext.Users.AsNoTracking()
            join userRole in dbContext.UserRoles.AsNoTracking()
                on employee.Id equals userRole.UserId
            join role in dbContext.Roles.AsNoTracking()
                on userRole.RoleId equals role.Id
            where employee.Id == request.WaiterId
            select new
            {
                employee.Id,
                employee.IsActive,
                employee.DisplayName,
                RoleName = role.Name
            }).ToArrayAsync(cancellationToken);

        if (waiterRoles.Length == 0
            || !waiterRoles[0].IsActive
            || !waiterRoles.Any(role => role.RoleName == EmployeeRoles.Waiter)
            || waiterRoles.Any(role => role.RoleName == EmployeeRoles.Manager))
        {
            throw WorkflowRequestException.BadRequest(
                "waiterId must identify an active employee with the Waiter role.");
        }

        var waiterDisplayName = waiterRoles[0].DisplayName;
        var tables = await dbContext.Tables
            .Where(table => tableIds.Contains(table.Id))
            .ToArrayAsync(cancellationToken);
        var foundTableIds = tables.Select(table => table.Id).ToHashSet();
        var missingTableIds = tableIds.Where(tableId => !foundTableIds.Contains(tableId)).ToArray();
        if (missingTableIds.Length > 0)
        {
            throw WorkflowRequestException.NotFound(
                "One or more requested tables do not exist.",
                new Dictionary<string, object?>
                {
                    ["missingTableIds"] = missingTableIds
                });
        }

        var alreadyAssignedTables = tables
            .Where(table => table.IsAssignedTo(request.WaiterId))
            .OrderBy(table => table.Number)
            .Select(table => table.Number)
            .ToArray();
        if (alreadyAssignedTables.Length > 0)
        {
            throw WorkflowRequestException.Conflict(
                $"The waiter is already assigned to table(s): {string.Join(", ", alreadyAssignedTables)}.",
                new Dictionary<string, object?>
                {
                    ["alreadyAssignedTableNumbers"] = alreadyAssignedTables
                });
        }

        var activeAssignments = await dbContext.TableAssignments
            .Where(assignment => tableIds.Contains(assignment.TableId)
                && assignment.EndedAt == null)
            .ToDictionaryAsync(assignment => assignment.TableId, cancellationToken);
        var inconsistentTableNumbers = tables
            .Where(table =>
                (table.AssignedWaiterId is null && activeAssignments.ContainsKey(table.Id))
                || (table.AssignedWaiterId is not null
                    && (!activeAssignments.TryGetValue(table.Id, out var assignment)
                        || assignment.WaiterId != table.AssignedWaiterId)))
            .OrderBy(table => table.Number)
            .Select(table => table.Number)
            .ToArray();
        if (inconsistentTableNumbers.Length > 0)
        {
            throw WorkflowRequestException.Conflict(
                "The table assignment history is inconsistent. Refresh the schedule before retrying.",
                new Dictionary<string, object?>
                {
                    ["tableNumbers"] = inconsistentTableNumbers
                });
        }

        var now = timeProvider.GetUtcNow();
        var assignmentsWithFutureStart = tables
                .Where(table => activeAssignments.TryGetValue(table.Id, out var assignment)
                    && assignment.AssignedAt > now)
                .OrderBy(table => table.Number)
                .Select(table => table.Number)
                .ToArray();
        if (assignmentsWithFutureStart.Length > 0)
        {
                throw WorkflowRequestException.Conflict(
                    "The server clock is earlier than the current assignment time. Refresh the schedule and retry.",
                    new Dictionary<string, object?>
                    {
                        ["tableNumbers"] = assignmentsWithFutureStart
                    });
        }

        var sessions = await dbContext.TableSessions
            .Where(session => tableIds.Contains(session.TableId))
            .Select(session => new { session.Id, session.TableId })
            .ToArrayAsync(cancellationToken);
        var tableIdBySessionId = sessions.ToDictionary(session => session.Id, session => session.TableId);
        var sessionIds = tableIdBySessionId.Keys.ToArray();
        var orders = sessionIds.Length == 0
            ? []
            : await dbContext.Orders
                .Where(order => sessionIds.Contains(order.TableSessionId)
                    && order.Status == OrderStatus.InProgress)
                .ToArrayAsync(cancellationToken);

        var invalidOrderIds = orders
            .Where(order => order.ClaimedByWaiterId is null
                || order.ClaimedByWaiterId == request.WaiterId)
            .Select(order => order.Id)
            .ToArray();
        if (invalidOrderIds.Length > 0)
        {
            throw WorkflowRequestException.Conflict(
                "One or more in-progress orders cannot be transferred to the requested waiter.",
                new Dictionary<string, object?>
                {
                    ["orderIds"] = invalidOrderIds
                });
        }

        var transferredCounts = tables.ToDictionary(table => table.Id, _ => 0);
        var affectedWaiterIds = tables
            .Select(table => table.AssignedWaiterId)
            .Append(request.WaiterId)
            .ToArray();

            foreach (var table in tables)
            {
                var previousWaiterId = table.AssignedWaiterId;
                try
                {
                    table.AssignTo(request.WaiterId);
                }
                catch (InvalidOperationException exception)
                {
                    throw WorkflowRequestException.Conflict(exception.Message);
                }

                if (previousWaiterId is null)
                {
                    auditTrailWriter.Add(
                        managerId,
                        nameof(Table),
                        table.Id,
                        table.Id,
                        AuditActions.TableAssigned);
                }
                else
                {
                    try
                    {
                        activeAssignments[table.Id].End(now);
                    }
                    catch (InvalidOperationException exception)
                    {
                        throw WorkflowRequestException.Conflict(exception.Message);
                    }

                    dbContext.TableAssignments.Add(
                        TableAssignment.Start(table.Id, request.WaiterId, now));
                    auditTrailWriter.Add(
                        managerId,
                        nameof(Table),
                        table.Id,
                        table.Id,
                        AuditActions.TableReassigned,
                        $"previousWaiterId={previousWaiterId:D};newWaiterId={request.WaiterId:D}");
                }

                foreach (var order in orders.Where(order =>
                    tableIdBySessionId[order.TableSessionId] == table.Id))
                {
                    var previousOrderWaiterId = order.ClaimedByWaiterId!.Value;
                    try
                    {
                        order.TransferTo(request.WaiterId);
                    }
                    catch (InvalidOperationException exception)
                    {
                        throw WorkflowRequestException.Conflict(exception.Message);
                    }

                    transferredCounts[table.Id]++;
                    auditTrailWriter.Add(
                        managerId,
                        nameof(Order),
                        order.Id,
                        table.Id,
                        AuditActions.OrderResponsibilityTransferred,
                        $"previousWaiterId={previousOrderWaiterId:D};newWaiterId={request.WaiterId:D}");
                }
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            await staffNotifier.NotifySafelyAsync(logger, "changed", affectedWaiterIds);

            return tables
                .OrderBy(table => table.Number)
                .Select(table => new ManagerTableAssignmentResponse(
                    table.Id,
                    table.Number,
                    request.WaiterId,
                    waiterDisplayName,
                    transferredCounts[table.Id]))
                .ToArray();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw WorkflowRequestException.Conflict(RefreshScheduleMessage);
        }
        catch (DbUpdateException exception)
            when (HasUniqueViolation(
                exception,
                DatabaseIndexNames.ActiveTableAssignmentTableId))
        {
            throw WorkflowRequestException.Conflict(RefreshScheduleMessage);
        }
        catch (PostgresException exception) when (RowLocks.IsLockTimeout(exception))
        {
            throw WorkflowRequestException.Conflict(
                "The schedule is being changed by another request. Refresh the schedule and try again.");
        }
    }

    public async Task<ManagerScheduleLockResponse> LockScheduleAsync(
        Guid managerId,
        CancellationToken cancellationToken)
    {
        var tables = await dbContext.Tables
            .OrderBy(table => table.Number)
            .ToArrayAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        ScheduleLock scheduleLock;
        try
        {
            scheduleLock = ScheduleLock.Lock(managerId, now, tables);
        }
        catch (UnassignedTablesException exception)
        {
            var detail = string.Join(
                "; ",
                exception.UnassignedTableNumbers.Select(number =>
                    $"Stolu br. {number} nije dodijeljen konobar"));
            throw WorkflowRequestException.Conflict(
                detail,
                new Dictionary<string, object?>
                {
                    ["unassignedTableNumbers"] = exception.UnassignedTableNumbers
                });
        }

        dbContext.ScheduleLocks.Add(scheduleLock);
        auditTrailWriter.Add(
            managerId,
            nameof(ScheduleLock),
            scheduleLock.Id,
            tableId: null,
            AuditActions.ScheduleLocked);
        await dbContext.SaveChangesAsync(cancellationToken);
        await staffNotifier.NotifySafelyAsync(logger, "changed", []);

        return new ManagerScheduleLockResponse(
            scheduleLock.Id,
            scheduleLock.LockedAt,
            scheduleLock.LockedByManagerId);
    }

    public async Task<ManagerTablesResponse> GetTablesAsync(
        CancellationToken cancellationToken)
    {
        var tables = await dbContext.Tables
            .AsNoTracking()
            .OrderBy(table => table.Number)
            .ToArrayAsync(cancellationToken);
        var tableIds = tables.Select(table => table.Id).ToArray();
        var activeSessions = tableIds.Length == 0
            ? []
            : await dbContext.TableSessions
                .AsNoTracking()
                .Where(session => tableIds.Contains(session.TableId)
                    && session.Status == TableSessionStatus.Active)
                .ToArrayAsync(cancellationToken);
        var activeSessionIds = activeSessions.Select(session => session.Id).ToArray();
        var countsBySessionId = activeSessionIds.Length == 0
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
        var latestScheduleLock = await dbContext.ScheduleLocks
            .AsNoTracking()
            .OrderByDescending(scheduleLock => scheduleLock.LockedAt)
            .FirstOrDefaultAsync(cancellationToken);
        var employeeIds = tables
            .Where(table => table.AssignedWaiterId.HasValue)
            .Select(table => table.AssignedWaiterId!.Value)
            .Append(latestScheduleLock?.LockedByManagerId ?? Guid.Empty)
            .Where(employeeId => employeeId != Guid.Empty)
            .Distinct()
            .ToArray();
        var displayNamesByEmployeeId = await GetDisplayNamesAsync(
            employeeIds,
            cancellationToken);

        var tableResponses = tables.Select(table =>
        {
            sessionsByTableId.TryGetValue(table.Id, out var session);
            var counts = session is not null
                && countsBySessionId.TryGetValue(session.Id, out var foundCounts)
                    ? foundCounts
                    : (Undelivered: 0, PendingIntervention: 0);

            return new ManagerTableResponse(
                table.Id,
                table.Number,
                table.AssignedWaiterId,
                table.AssignedWaiterId is Guid waiterId
                    && displayNamesByEmployeeId.TryGetValue(waiterId, out var waiterName)
                        ? waiterName
                        : null,
                session?.Id,
                session?.OpenedAt,
                counts.Undelivered,
                counts.PendingIntervention);
        }).ToArray();

        var lastLockResponse = latestScheduleLock is null
            ? null
            : new ManagerLastScheduleLockResponse(
                latestScheduleLock.LockedAt,
                displayNamesByEmployeeId.TryGetValue(
                    latestScheduleLock.LockedByManagerId,
                    out var managerName)
                    ? managerName
                    : null);

        return new ManagerTablesResponse(lastLockResponse, tableResponses);
    }

    public async Task<IReadOnlyCollection<ManagerWaiterResponse>> GetWaitersAsync(
        CancellationToken cancellationToken)
    {
        var employeesAndRoles = await (
            from employee in dbContext.Users.AsNoTracking()
            join userRole in dbContext.UserRoles.AsNoTracking()
                on employee.Id equals userRole.UserId
            join role in dbContext.Roles.AsNoTracking()
                on userRole.RoleId equals role.Id
            where employee.IsActive
                && (role.Name == EmployeeRoles.Waiter || role.Name == EmployeeRoles.Manager)
            select new
            {
                employee.Id,
                employee.DisplayName,
                RoleName = role.Name
            }).ToArrayAsync(cancellationToken);
        var waiters = employeesAndRoles
            .GroupBy(employee => employee.Id)
            .Where(group => group.Any(employee => employee.RoleName == EmployeeRoles.Waiter)
                && !group.Any(employee => employee.RoleName == EmployeeRoles.Manager))
            .Select(group => new
            {
                Id = group.Key,
                DisplayName = group.First().DisplayName
            })
            .OrderBy(employee => employee.DisplayName)
            .ThenBy(employee => employee.Id)
            .ToArray();
        if (waiters.Length == 0)
        {
            return [];
        }

        var waiterIds = waiters.Select(waiter => waiter.Id).ToArray();
        var assignedTables = await dbContext.Tables
            .AsNoTracking()
            .Where(table => table.AssignedWaiterId.HasValue
                && waiterIds.Contains(table.AssignedWaiterId.Value))
            .OrderBy(table => table.Number)
            .Select(table => new { WaiterId = table.AssignedWaiterId!.Value, table.Number })
            .ToArrayAsync(cancellationToken);
        var tableNumbersByWaiterId = assignedTables
            .GroupBy(table => table.WaiterId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyCollection<int>)group.Select(table => table.Number).ToArray());

        return waiters.Select(waiter =>
        {
            var tableNumbers = tableNumbersByWaiterId.TryGetValue(waiter.Id, out var assigned)
                ? assigned
                : Array.Empty<int>();
            return new ManagerWaiterResponse(
                waiter.Id,
                waiter.DisplayName,
                tableNumbers.Count,
                tableNumbers);
        }).ToArray();
    }

    public async Task<IReadOnlyCollection<ManagerOrderResponse>> GetOrdersAsync(
        CancellationToken cancellationToken)
    {
        var orders = await dbContext.Orders
            .AsNoTracking()
            .Include(order => order.Items)
            .OrderBy(order => order.CreatedAt)
            .ThenBy(order => order.Id)
            .ToArrayAsync(cancellationToken);
        if (orders.Length == 0)
        {
            return [];
        }

        var sessionIds = orders.Select(order => order.TableSessionId).Distinct().ToArray();
        var tableNumbersBySessionId = await (
            from session in dbContext.TableSessions.AsNoTracking()
            join table in dbContext.Tables.AsNoTracking()
                on session.TableId equals table.Id
            where sessionIds.Contains(session.Id)
            select new { session.Id, table.Number })
            .ToDictionaryAsync(row => row.Id, row => row.Number, cancellationToken);
        var waiterIds = orders
            .Where(order => order.ClaimedByWaiterId.HasValue)
            .Select(order => order.ClaimedByWaiterId!.Value)
            .Distinct()
            .ToArray();
        var displayNamesByWaiterId = await GetDisplayNamesAsync(waiterIds, cancellationToken);

        return orders.Select(order => new ManagerOrderResponse(
            order.Id,
            tableNumbersBySessionId[order.TableSessionId],
            order.Status == OrderStatus.New ? "Received" : order.Status.ToString(),
            order.DeliveryOutcome switch
            {
                Domain.DeliveryOutcome.WithoutIssue => "ok",
                Domain.DeliveryOutcome.WithIssue => "issue",
                _ => null
            },
            order.InterventionStatus.ToString(),
            order.CreatedAt,
            order.ClaimedAt,
            order.ClaimedByWaiterId,
            order.ClaimedByWaiterId is Guid waiterId
                && displayNamesByWaiterId.TryGetValue(waiterId, out var displayName)
                    ? displayName
                    : null,
            order.Items.Select(item => new ManagerInterventionItemResponse(
                item.DrinkName,
                item.Quantity)).ToArray())).ToArray();
    }

    private async Task<Dictionary<Guid, string>> GetDisplayNamesAsync(
        IReadOnlyCollection<Guid> employeeIds,
        CancellationToken cancellationToken)
    {
        if (employeeIds.Count == 0)
        {
            return [];
        }

        return await dbContext.Users
            .AsNoTracking()
            .Where(employee => employeeIds.Contains(employee.Id))
            .ToDictionaryAsync(
                employee => employee.Id,
                employee => employee.DisplayName,
                cancellationToken);
    }

    private static bool HasUniqueViolation(DbUpdateException exception, string indexName)
    {
        return exception.InnerException is PostgresException postgresException
            && postgresException.SqlState == PostgresErrorCodes.UniqueViolation
            && postgresException.ConstraintName == indexName;
    }
}
