using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using BeverageService.Api.Models;
using BeverageService.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BeverageService.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(EmployeeAuthenticationService authenticationService) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("login")]
    [ProducesResponseType<EmployeeLoginResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<EmployeeLoginResponse>> Login(
        EmployeeLoginRequest request)
    {
        var response = await authenticationService.LoginAsync(request.UserName, request.Password);
        if (response is null)
        {
            return InvalidCredentialsProblem();
        }

        return Ok(response);
    }

    [Authorize(Policy = EmployeeTokenService.StaffAuthorizationPolicy)]
    [HttpGet("me")]
    [ProducesResponseType<EmployeeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public ActionResult<EmployeeResponse> Me()
    {
        if (!User.TryGetEmployeeId(out var employeeId))
        {
            return Unauthorized();
        }

        var displayName = User.FindFirst(JwtRegisteredClaimNames.Name)?.Value;
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return Unauthorized();
        }

        var roles = User.FindAll(EmployeeTokenService.RoleClaim)
            .Concat(User.FindAll(ClaimTypes.Role))
            .Select(claim => claim.Value)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        return Ok(new EmployeeResponse(employeeId, displayName, roles));
    }

    private ObjectResult InvalidCredentialsProblem()
    {
        var problem = new ProblemDetails
        {
            Type = "about:blank",
            Title = "Unauthorized",
            Status = StatusCodes.Status401Unauthorized,
            Detail = EmployeeAuthenticationService.InvalidCredentialsMessage,
            Instance = HttpContext.Request.Path
        };
        var result = new ObjectResult(problem)
        {
            StatusCode = StatusCodes.Status401Unauthorized
        };
        result.ContentTypes.Add("application/problem+json");
        return result;
    }
}
