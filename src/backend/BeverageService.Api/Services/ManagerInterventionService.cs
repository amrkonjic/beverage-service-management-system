using BeverageService.Api.Models;
using BeverageService.Domain;
using BeverageService.Infrastructure.Auditing;
using BeverageService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BeverageService.Api.Services;

public sealed class ManagerInterventionService(
    BsmsDbContext dbContext,
    AuditTrailWriter auditTrailWriter,
    ILogger<ManagerInterventionService> logger,
    IStaffNotifier staffNotifier)
{
    public const string AuthorizationPolicy = "Manager";

    private const string RefreshOrderMessage =
        "The order changed while you were acting. Refresh the intervention list and try again.";

    public async Task<IReadOnlyCollection<ManagerInterventionResponse>> GetInterventionsAsync(
        CancellationToken cancellationToken)
    {
        var orders = await dbContext.Orders
            .AsNoTracking()
            .Include(order => order.Items)
            .Where(order => order.InterventionStatus == InterventionStatus.Pending)
            .OrderBy(order => order.DeliveredAt)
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
        var waiterNamesById = waiterIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await dbContext.Users
                .AsNoTracking()
                .Where(employee => waiterIds.Contains(employee.Id))
                .ToDictionaryAsync(
                    employee => employee.Id,
                    employee => employee.DisplayName,
                    cancellationToken);

        return orders.Select(order => new ManagerInterventionResponse(
            order.Id,
            tableNumbersBySessionId[order.TableSessionId],
            order.DeliveredAt,
            order.ClaimedByWaiterId,
            order.ClaimedByWaiterId is Guid waiterId
                && waiterNamesById.TryGetValue(waiterId, out var displayName)
                    ? displayName
                    : null,
            order.Items.Select(item => new ManagerInterventionItemResponse(
                item.DrinkName,
                item.Quantity)).ToArray())).ToArray();
    }

    public async Task<ManagerInterventionActionResponse> ResolveInterventionAsync(
        Guid orderId,
        Guid managerId,
        string note,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(note))
        {
            throw WorkflowRequestException.BadRequest(
                "An intervention resolution note is required.");
        }

        var trimmedNote = note.Trim();
        if (trimmedNote.Length > Order.MaximumInterventionResolutionNoteLength)
        {
            throw WorkflowRequestException.BadRequest(
                $"The intervention resolution note cannot exceed {Order.MaximumInterventionResolutionNoteLength} characters.");
        }

        var order = await dbContext.Orders
            .SingleOrDefaultAsync(candidate => candidate.Id == orderId, cancellationToken);
        if (order is null)
        {
            throw WorkflowRequestException.NotFound("The order does not exist.");
        }

        if (order.InterventionStatus != InterventionStatus.Pending)
        {
            throw WorkflowRequestException.Conflict(
                "The order has no pending manager intervention.");
        }

        var tableId = await dbContext.TableSessions
            .Where(session => session.Id == order.TableSessionId)
            .Select(session => session.TableId)
            .SingleAsync(cancellationToken);
        var assignedWaiterId = await dbContext.Tables
            .Where(table => table.Id == tableId)
            .Select(table => table.AssignedWaiterId)
            .SingleAsync(cancellationToken);

        try
        {
            order.ResolveIntervention(managerId, trimmedNote);
        }
        catch (ArgumentException exception)
        {
            throw WorkflowRequestException.BadRequest(exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            throw WorkflowRequestException.Conflict(exception.Message);
        }

        auditTrailWriter.Add(
            managerId,
            nameof(Order),
            order.Id,
            tableId,
            AuditActions.InterventionResolved);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw WorkflowRequestException.Conflict(RefreshOrderMessage);
        }

        await staffNotifier.NotifySafelyAsync(logger, "changed", [assignedWaiterId]);
        return new ManagerInterventionActionResponse(
            order.Id,
            order.InterventionStatus.ToString(),
            order.InterventionResolvedByManagerId,
            order.InterventionResolvedAt,
            order.InterventionResolutionNote);
    }
}
