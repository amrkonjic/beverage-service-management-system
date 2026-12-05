using BeverageService.Api.Models;
using BeverageService.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BeverageService.Api.Controllers;

[ApiController]
[Route("api/waiter")]
[Authorize(Policy = WaiterWorkflowService.AuthorizationPolicy)]
public sealed class WaiterController(WaiterWorkflowService waiterWorkflowService) : ControllerBase
{
    [HttpGet("orders")]
    [ProducesResponseType<WaiterOrdersResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<WaiterOrdersResponse>> GetOrders(
        CancellationToken cancellationToken)
    {
        if (!TryGetWaiterId(out var waiterId))
        {
            return Unauthorized();
        }

        try
        {
            return Ok(await waiterWorkflowService.GetOrdersAsync(waiterId, cancellationToken));
        }
        catch (WaiterRequestException exception)
        {
            return ToProblem(exception);
        }
    }

    [HttpGet("tables")]
    [ProducesResponseType<IReadOnlyCollection<WaiterTableResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyCollection<WaiterTableResponse>>> GetTables(
        CancellationToken cancellationToken)
    {
        if (!TryGetWaiterId(out var waiterId))
        {
            return Unauthorized();
        }

        try
        {
            return Ok(await waiterWorkflowService.GetTablesAsync(waiterId, cancellationToken));
        }
        catch (WaiterRequestException exception)
        {
            return ToProblem(exception);
        }
    }

    [HttpPost("orders/{id:guid}/take")]
    [ProducesResponseType<WaiterOrderActionResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<WaiterOrderActionResponse>> TakeOrder(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (!TryGetWaiterId(out var waiterId))
        {
            return Unauthorized();
        }

        try
        {
            return Ok(await waiterWorkflowService.TakeOrderAsync(id, waiterId, cancellationToken));
        }
        catch (WaiterRequestException exception)
        {
            return ToProblem(exception);
        }
    }

    [HttpPost("orders/{id:guid}/deliver")]
    [ProducesResponseType<WaiterOrderActionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<WaiterOrderActionResponse>> DeliverOrder(
        Guid id,
        DeliverWaiterOrderRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetWaiterId(out var waiterId))
        {
            return Unauthorized();
        }

        try
        {
            return Ok(await waiterWorkflowService.DeliverOrderAsync(
                id,
                waiterId,
                request.Outcome,
                cancellationToken));
        }
        catch (WaiterRequestException exception)
        {
            return ToProblem(exception);
        }
    }

    private bool TryGetWaiterId(out Guid waiterId)
    {
        return User.TryGetEmployeeId(out waiterId);
    }

    private ObjectResult ToProblem(WaiterRequestException exception)
    {
        return StatusCode(
            exception.StatusCode,
            new ProblemDetails
            {
                Status = exception.StatusCode,
                Title = "Waiter request was rejected.",
                Detail = exception.Message
            });
    }
}
