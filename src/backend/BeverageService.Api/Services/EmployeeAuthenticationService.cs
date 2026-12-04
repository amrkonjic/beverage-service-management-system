using BeverageService.Api.Models;
using BeverageService.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace BeverageService.Api.Services;

public sealed class EmployeeAuthenticationService(
    UserManager<Employee> userManager,
    SignInManager<Employee> signInManager,
    EmployeeTokenService tokenService)
{
    public const string InvalidCredentialsMessage = "Invalid username or password.";

    public async Task<EmployeeLoginResponse?> LoginAsync(string userName, string password)
    {
        var employee = await userManager.FindByNameAsync(userName);
        if (employee is null)
        {
            return null;
        }

        var signInResult = await signInManager.CheckPasswordSignInAsync(
            employee,
            password,
            lockoutOnFailure: true);
        if (!signInResult.Succeeded || !employee.IsActive)
        {
            return null;
        }

        var roles = await userManager.GetRolesAsync(employee);
        return tokenService.Issue(employee, roles.Order(StringComparer.Ordinal).ToArray());
    }
}
