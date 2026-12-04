using System.Security.Claims;
using BeverageService.Api.Services;

namespace BeverageService.Api.Tests;

public sealed class EmployeeClaimsPrincipalExtensionsTests
{
    [Fact]
    public void TryGetEmployeeIdReadsJwtSubjectClaim()
    {
        var employeeId = Guid.NewGuid();
        var principal = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim("sub", employeeId.ToString("D"))]));

        var result = principal.TryGetEmployeeId(out var actualEmployeeId);

        Assert.True(result);
        Assert.Equal(employeeId, actualEmployeeId);
    }

    [Fact]
    public void TryGetEmployeeIdSupportsMappedNameIdentifierClaim()
    {
        var employeeId = Guid.NewGuid();
        var principal = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, employeeId.ToString("D"))]));

        var result = principal.TryGetEmployeeId(out var actualEmployeeId);

        Assert.True(result);
        Assert.Equal(employeeId, actualEmployeeId);
    }
}
