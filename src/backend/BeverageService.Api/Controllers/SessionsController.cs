using BeverageService.Api.Models;
using BeverageService.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BeverageService.Api.Controllers;

[ApiController]
[Route("api/sessions")]
[Authorize(Policy = EmployeeTokenService.StaffAuthorizationPolicy)]
public sealed class SessionsController(SessionWorkflowService sessionWorkflowService) : ControllerBase
{
    [HttpPost("{id:guid}/close")]
    [ProducesResponseType<CloseSessionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CloseSessionResponse>> Close(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (!User.TryGetEmployeeId(out var employeeId))
        {
            return Unauthorized();
        }

        try
        {
            return Ok(await sessionWorkflowService.CloseSessionAsync(
                id,
                employeeId,
                User.IsInRole(EmployeeRoles.Manager),
                cancellationToken));
        }
        catch (WorkflowRequestException exception)
        {
            return StatusCode(
                exception.StatusCode,
                new ProblemDetails
                {
                    Status = exception.StatusCode,
                    Title = "Session request was rejected.",
                    Detail = exception.Message
                });
        }
    }
}
