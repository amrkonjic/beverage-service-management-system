using BeverageService.Api.Models;
using BeverageService.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BeverageService.Api.Controllers;

[ApiController]
[Route("api/manager")]
[Authorize(Policy = ManagerInterventionService.AuthorizationPolicy)]
public sealed class ManagerController(
    ManagerInterventionService managerInterventionService,
    ManagerOperationsService managerOperationsService) : ControllerBase
{
    [HttpPost("table-assignments")]
    [ProducesResponseType<IReadOnlyCollection<ManagerTableAssignmentResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IReadOnlyCollection<ManagerTableAssignmentResponse>>> AssignTables(
        ManagerTableAssignmentRequest request,
        CancellationToken cancellationToken)
    {
        if (!User.TryGetEmployeeId(out var managerId))
        {
            return Unauthorized();
        }

        try
        {
            return Ok(await managerOperationsService.AssignTablesAsync(
                managerId,
                request,
                cancellationToken));
        }
        catch (WorkflowRequestException exception)
        {
            return ToProblem(exception);
        }
    }

    [HttpPost("schedule/lock")]
    [ProducesResponseType<ManagerScheduleLockResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ManagerScheduleLockResponse>> LockSchedule(
        CancellationToken cancellationToken)
    {
        if (!User.TryGetEmployeeId(out var managerId))
        {
            return Unauthorized();
        }

        try
        {
            return Ok(await managerOperationsService.LockScheduleAsync(
                managerId,
                cancellationToken));
        }
        catch (WorkflowRequestException exception)
        {
            return ToProblem(exception);
        }
    }

    [HttpGet("tables")]
    [ProducesResponseType<ManagerTablesResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ManagerTablesResponse>> GetTables(
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await managerOperationsService.GetTablesAsync(cancellationToken));
        }
        catch (WorkflowRequestException exception)
        {
            return ToProblem(exception);
        }
    }

    [HttpGet("waiters")]
    [ProducesResponseType<IReadOnlyCollection<ManagerWaiterResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyCollection<ManagerWaiterResponse>>> GetWaiters(
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await managerOperationsService.GetWaitersAsync(cancellationToken));
        }
        catch (WorkflowRequestException exception)
        {
            return ToProblem(exception);
        }
    }

    [HttpGet("orders")]
    [ProducesResponseType<IReadOnlyCollection<ManagerOrderResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyCollection<ManagerOrderResponse>>> GetOrders(
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await managerOperationsService.GetOrdersAsync(cancellationToken));
        }
        catch (WorkflowRequestException exception)
        {
            return ToProblem(exception);
        }
    }

    [HttpGet("interventions")]
    [ProducesResponseType<IReadOnlyCollection<ManagerInterventionResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyCollection<ManagerInterventionResponse>>> GetInterventions(
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await managerInterventionService.GetInterventionsAsync(cancellationToken));
        }
        catch (WorkflowRequestException exception)
        {
            return ToProblem(exception);
        }
    }

    [HttpPost("orders/{id:guid}/resolve-intervention")]
    [ProducesResponseType<ManagerInterventionActionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ManagerInterventionActionResponse>> ResolveIntervention(
        Guid id,
        ResolveManagerInterventionRequest request,
        CancellationToken cancellationToken)
    {
        if (!User.TryGetEmployeeId(out var managerId))
        {
            return Unauthorized();
        }

        try
        {
            return Ok(await managerInterventionService.ResolveInterventionAsync(
                id,
                managerId,
                request.Note,
                cancellationToken));
        }
        catch (WorkflowRequestException exception)
        {
            return ToProblem(exception);
        }
    }

    private ObjectResult ToProblem(WorkflowRequestException exception)
    {
        var problem = new ProblemDetails
        {
            Status = exception.StatusCode,
            Title = "Manager request was rejected.",
            Detail = exception.Message
        };
        foreach (var extension in exception.Extensions)
        {
            problem.Extensions[extension.Key] = extension.Value;
        }

        return StatusCode(exception.StatusCode, problem);
    }
}
