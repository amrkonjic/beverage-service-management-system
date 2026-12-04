using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace BeverageService.Api.Services;

public static class EmployeeClaimsPrincipalExtensions
{
    public static bool TryGetEmployeeId(this ClaimsPrincipal principal, out Guid employeeId)
    {
        ArgumentNullException.ThrowIfNull(principal);

        var claim = principal.FindFirst(JwtRegisteredClaimNames.Sub)
            ?? principal.FindFirst(ClaimTypes.NameIdentifier);
        return Guid.TryParse(claim?.Value, out employeeId) && employeeId != Guid.Empty;
    }
}
