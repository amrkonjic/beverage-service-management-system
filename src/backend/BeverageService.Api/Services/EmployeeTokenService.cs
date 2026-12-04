using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using BeverageService.Api.Models;
using BeverageService.Infrastructure.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace BeverageService.Api.Services;

public sealed class EmployeeTokenService
{
    public const string AuthenticationScheme = "Employee";
    public const string StaffAuthorizationPolicy = "Staff";
    public const string Issuer = "BeverageService.Api.Employee";
    public const string Audience = "BeverageService.Employee";
    public const string RoleClaim = "role";

    private readonly EmployeeTokenOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly SigningCredentials _signingCredentials;

    public EmployeeTokenService(
        IOptions<EmployeeTokenOptions> options,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _options = options.Value;
        _timeProvider = timeProvider;
        var keyBytes = Encoding.UTF8.GetBytes(_options.SigningKey);
        if (keyBytes.Length < 32)
        {
            throw new InvalidOperationException(
                "Employee:SigningKey must contain at least 32 UTF-8 bytes. Set it with dotnet user-secrets.");
        }

        _signingCredentials = new SigningCredentials(
            new SymmetricSecurityKey(keyBytes),
            SecurityAlgorithms.HmacSha256);
    }

    public EmployeeLoginResponse Issue(Employee employee, IReadOnlyCollection<string> roles)
    {
        ArgumentNullException.ThrowIfNull(employee);
        ArgumentNullException.ThrowIfNull(roles);

        var expiresAt = _timeProvider.GetUtcNow().AddHours(_options.TokenHours);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, employee.Id.ToString("D")),
            new(JwtRegisteredClaimNames.Name, employee.DisplayName)
        };
        claims.AddRange(roles.Select(role => new Claim(RoleClaim, role)));

        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims: claims,
            expires: expiresAt.UtcDateTime,
            signingCredentials: _signingCredentials);

        return new EmployeeLoginResponse(
            new JwtSecurityTokenHandler().WriteToken(token),
            expiresAt,
            new EmployeeResponse(employee.Id, employee.DisplayName, roles.ToArray()));
    }
}
