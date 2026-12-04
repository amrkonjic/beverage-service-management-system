using System.ComponentModel.DataAnnotations;

namespace BeverageService.Api.Models;

public sealed record EmployeeLoginRequest(
    [Required] string UserName,
    [Required] string Password);

public sealed record EmployeeResponse(Guid Id, string DisplayName, IReadOnlyCollection<string> Roles);

public sealed record EmployeeLoginResponse(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    EmployeeResponse User);
