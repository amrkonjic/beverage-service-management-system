using BeverageService.Api.Models;
using BeverageService.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BeverageService.Api.Controllers;

[ApiController]
[Route("api/manager")]
[Authorize(Policy = ManagerInterventionService.AuthorizationPolicy)]
public sealed class ManagerController(
    ManagerInterventionService managerInterventionService) : ControllerBase
{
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
        return StatusCode(
            exception.StatusCode,
            new ProblemDetails
            {
                Status = exception.StatusCode,
                Title = "Manager request was rejected.",
                Detail = exception.Message
            });
    }
}
