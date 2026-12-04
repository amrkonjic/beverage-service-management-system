using BeverageService.Api.Models;
using BeverageService.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BeverageService.Api.Controllers;

[ApiController]
[Route("api/guest")]
public sealed class GuestController(GuestOrderingService guestOrderingService) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("access")]
    [ProducesResponseType<GuestAccessResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<GuestAccessResponse>> CreateAccess(
        GuestAccessRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await guestOrderingService.AccessAsync(request.TableCode, cancellationToken));
        }
        catch (GuestRequestException exception)
        {
            return ToProblem(exception);
        }
    }

    [Authorize(Policy = GuestTokenService.AuthorizationPolicy)]
    [HttpGet("menu")]
    [ProducesResponseType<IReadOnlyCollection<MenuDrinkResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyCollection<MenuDrinkResponse>>> GetMenu(
        CancellationToken cancellationToken)
    {
        if (!GuestTokenService.TryGetAccess(User, out var access) || access is null)
        {
            return Unauthorized();
        }

        try
        {
            return Ok(await guestOrderingService.GetMenuAsync(access.TableId, cancellationToken));
        }
        catch (GuestRequestException exception)
        {
            return ToProblem(exception);
        }
    }

    [Authorize(Policy = GuestTokenService.AuthorizationPolicy)]
    [HttpPost("orders")]
    [ProducesResponseType<GuestOrderResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<GuestOrderResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<GuestOrderResponse>> SubmitOrder(
        [FromBody] IReadOnlyCollection<GuestOrderItemRequest?>? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (!GuestTokenService.TryGetAccess(User, out var access) || access is null)
        {
            return ToProblem(GuestRequestException.Unauthorized(
                "The guest token is invalid. Please scan the QR code again."));
        }

        try
        {
            var submission = await guestOrderingService.SubmitOrderAsync(
                access,
                idempotencyKey,
                request,
                cancellationToken);

            return StatusCode(
                submission.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK,
                submission.Response);
        }
        catch (GuestRequestException exception)
        {
            return ToProblem(exception);
        }
    }

    private ObjectResult ToProblem(GuestRequestException exception)
    {
        var problem = new ProblemDetails
        {
            Status = exception.StatusCode,
            Title = "Guest request was rejected.",
            Detail = exception.Message
        };
        if (exception.Errors.Count > 0)
        {
            problem.Extensions["errors"] = exception.Errors;
        }

        return StatusCode(
            exception.StatusCode,
            problem);
    }
}
