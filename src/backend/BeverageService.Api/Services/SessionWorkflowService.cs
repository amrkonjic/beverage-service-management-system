using BeverageService.Api.Models;
using BeverageService.Domain;
using BeverageService.Infrastructure.Auditing;
using BeverageService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BeverageService.Api.Services;

public sealed class SessionWorkflowService(
    BsmsDbContext dbContext,
    AuditTrailWriter auditTrailWriter,
    TimeProvider timeProvider)
{
    private const string RefreshSessionMessage =
        "The table session changed while you were acting. Refresh the table list and try again.";

    public async Task<CloseSessionResponse> CloseSessionAsync(
        Guid sessionId,
        Guid employeeId,
        bool isManager,
        CancellationToken cancellationToken)
    {
        var session = await dbContext.TableSessions
            .SingleOrDefaultAsync(candidate => candidate.Id == sessionId, cancellationToken);
        if (session is null)
        {
            throw WorkflowRequestException.NotFound("The table session does not exist.");
        }

        var table = await dbContext.Tables
            .SingleOrDefaultAsync(candidate => candidate.Id == session.TableId, cancellationToken);
        if (table is null)
        {
            throw WorkflowRequestException.NotFound("The table for this session does not exist.");
        }

        if (!isManager && table.AssignedWaiterId != employeeId)
        {
            throw WorkflowRequestException.Forbidden(
                "Only the waiter assigned to this table or a manager can close the session.");
        }

        var orders = await dbContext.Orders
            .Where(order => order.TableSessionId == session.Id)
            .ToArrayAsync(cancellationToken);

        var closedAt = timeProvider.GetUtcNow();
        try
        {
            session.Close(employeeId, closedAt, orders);
        }
        catch (InvalidOperationException exception)
        {
            throw WorkflowRequestException.Conflict(exception.Message);
        }

        auditTrailWriter.Add(
            employeeId,
            nameof(TableSession),
            session.Id,
            table.Id,
            AuditActions.SessionClosed);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw WorkflowRequestException.Conflict(RefreshSessionMessage);
        }

        return new CloseSessionResponse(
            session.Id,
            session.Status.ToString(),
            employeeId,
            closedAt);
    }
}
