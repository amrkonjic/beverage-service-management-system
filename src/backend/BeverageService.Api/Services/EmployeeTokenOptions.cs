using System.Text;
using Microsoft.Extensions.Options;

namespace BeverageService.Api.Services;

public sealed class EmployeeTokenOptions
{
    public const string SectionName = "Employee";

    public string SigningKey { get; set; } = string.Empty;

    public int TokenHours { get; set; } = 12;
}

public sealed class EmployeeTokenOptionsValidator(
    IConfiguration configuration) : IValidateOptions<EmployeeTokenOptions>
{
    public ValidateOptionsResult Validate(string? name, EmployeeTokenOptions options)
    {
        var employeeKeyBytes = Encoding.UTF8.GetBytes(options.SigningKey ?? string.Empty);
        var guestKeyBytes = Encoding.UTF8.GetBytes(
            configuration["Guest:SigningKey"] ?? string.Empty);
        return employeeKeyBytes.AsSpan().SequenceEqual(guestKeyBytes)
            ? ValidateOptionsResult.Fail("Employee:SigningKey must differ from Guest:SigningKey.")
            : ValidateOptionsResult.Success;
    }
}
