using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using BeverageService.Api.Models;
using BeverageService.Api.Services;
using BeverageService.Domain;
using BeverageService.Infrastructure.Identity;
using BeverageService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;

namespace BeverageService.Infrastructure.IntegrationTests;

[Collection(PostgreSqlCollection.Name)]
public sealed class EmployeeAuthApiTests(PostgreSqlFixture fixture)
{
    private const string ValidPassword = "Correct!Passw0rd";

    [Fact]
    public async Task LoginIssuesEmployeeTokenAndMeReturnsEmployeeDetails()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var employee = await CreateEmployeeAsync(
            factory,
            "waiter-login@bsms.local",
            "Alex Waiter",
            EmployeeRoles.Waiter);

        var login = await LoginAsync(client, employee.UserName!, ValidPassword);

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var response = await login.Content.ReadFromJsonAsync<EmployeeLoginResponse>();
        Assert.NotNull(response);
        Assert.Equal(employee.Id, response.User.Id);
        Assert.Equal("Alex Waiter", response.User.DisplayName);
        Assert.Equal(new[] { EmployeeRoles.Waiter }, response.User.Roles);
        Assert.InRange(
            response.ExpiresAt,
            factory.Clock.GetUtcNow().AddHours(12).AddSeconds(-1),
            factory.Clock.GetUtcNow().AddHours(12).AddSeconds(1));

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(response.AccessToken);
        Assert.Equal(EmployeeTokenService.Issuer, jwt.Issuer);
        Assert.Contains(EmployeeTokenService.Audience, jwt.Audiences);
        Assert.Equal(employee.Id.ToString("D"), jwt.Claims.Single(claim => claim.Type == "sub").Value);
        Assert.Equal(
            EmployeeRoles.Waiter,
            jwt.Claims.Single(claim => claim.Type == EmployeeTokenService.RoleClaim).Value);

        var me = await GetMeAsync(client, response.AccessToken);

        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var currentEmployee = await me.Content.ReadFromJsonAsync<EmployeeResponse>();
        Assert.NotNull(currentEmployee);
        Assert.Equal(employee.Id, currentEmployee.Id);
        Assert.Equal("Alex Waiter", currentEmployee.DisplayName);
        Assert.Equal(new[] { EmployeeRoles.Waiter }, currentEmployee.Roles);
    }

    [Fact]
    public async Task InvalidPasswordUnknownUserAndInactiveUserReturnIdenticalUnauthorizedBodies()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var activeEmployee = await CreateEmployeeAsync(
            factory,
            "active-login@bsms.local",
            "Active Employee",
            EmployeeRoles.Waiter);
        var inactiveEmployee = await CreateEmployeeAsync(
            factory,
            "inactive-login@bsms.local",
            "Inactive Employee",
            EmployeeRoles.Manager,
            isActive: false);

        var wrongPassword = await LoginAsync(client, activeEmployee.UserName!, "Wrong!Passw0rd");
        var unknownUser = await LoginAsync(client, "unknown@bsms.local", ValidPassword);
        var inactive = await LoginAsync(client, inactiveEmployee.UserName!, ValidPassword);

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownUser.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, inactive.StatusCode);
        var bodies = await Task.WhenAll(
            wrongPassword.Content.ReadAsStringAsync(),
            unknownUser.Content.ReadAsStringAsync(),
            inactive.Content.ReadAsStringAsync());
        Assert.All(bodies, body => Assert.Equal(bodies[0], body));
        Assert.Contains(EmployeeAuthenticationService.InvalidCredentialsMessage, bodies[0]);
    }

    [Fact]
    public async Task FiveFailedLoginsLockAccountEvenWhenNextPasswordIsCorrect()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var employee = await CreateEmployeeAsync(
            factory,
            "lockout@bsms.local",
            "Lockout Employee",
            EmployeeRoles.Waiter);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            var failure = await LoginAsync(client, employee.UserName!, "Wrong!Passw0rd");
            Assert.Equal(HttpStatusCode.Unauthorized, failure.StatusCode);
        }

        var correctPassword = await LoginAsync(client, employee.UserName!, ValidPassword);

        Assert.Equal(HttpStatusCode.Unauthorized, correctPassword.StatusCode);
        await using var dbContext = fixture.CreateDbContext();
        var savedEmployee = await dbContext.Users.SingleAsync(user => user.Id == employee.Id);
        Assert.NotNull(savedEmployee.LockoutEnd);
        Assert.InRange(
            savedEmployee.LockoutEnd.Value,
            factory.Clock.GetUtcNow().AddMinutes(15).AddSeconds(-5),
            factory.Clock.GetUtcNow().AddMinutes(15).AddSeconds(5));
    }

    [Fact]
    public async Task MeRejectsMissingRandomWrongSignatureAndExpiredTokens()
    {
        using var factory = CreateFactory(
            initialTime: DateTimeOffset.UtcNow.AddHours(-1));
        using var client = factory.CreateClient();
        var employee = await CreateEmployeeAsync(
            factory,
            "token-check@bsms.local",
            "Token Check",
            EmployeeRoles.Manager);
        var login = await LoginAsync(client, employee.UserName!, ValidPassword);
        var token = await login.Content.ReadFromJsonAsync<EmployeeLoginResponse>();
        Assert.NotNull(token);

        var noToken = await client.GetAsync("/api/auth/me");
        var randomToken = await GetMeAsync(client, "not-a-jwt");
        var wrongSignatureToken = await GetMeAsync(
            client,
            CreateEmployeeTokenWithAnotherSigningKey(employee.Id));

        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, randomToken.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongSignatureToken.StatusCode);

        factory.Clock.Advance(TimeSpan.FromHours(13));
        var expiredToken = await GetMeAsync(client, token.AccessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, expiredToken.StatusCode);
    }

    [Fact]
    public async Task GuestAndEmployeeTokensCannotCrossAuthenticationSchemes()
    {
        var table = Table.Create(Random.Shared.Next(1, int.MaxValue));
        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.Tables.Add(table);
            await dbContext.SaveChangesAsync();
        }

        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var employee = await CreateEmployeeAsync(
            factory,
            "scheme-check@bsms.local",
            "Scheme Check",
            EmployeeRoles.Waiter);
        var login = await LoginAsync(client, employee.UserName!, ValidPassword);
        var employeeLogin = await login.Content.ReadFromJsonAsync<EmployeeLoginResponse>();
        Assert.NotNull(employeeLogin);

        var guestAccessResponse = await client.PostAsJsonAsync(
            "/api/guest/access",
            new { tableCode = table.PublicCode.ToString("D") });
        var guestAccess = await guestAccessResponse.Content.ReadFromJsonAsync<GuestAccessResponse>();
        Assert.NotNull(guestAccess);

        var guestTokenOnMe = await GetMeAsync(client, guestAccess.AccessToken);
        var employeeTokenOnGuestMenu = await GetGuestMenuAsync(client, employeeLogin.AccessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, guestTokenOnMe.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, employeeTokenOnGuestMenu.StatusCode);
    }

    [Fact]
    public void ApplicationDoesNotStartWithShortOrSharedEmployeeSigningKey()
    {
        using var shortKeyFactory = CreateFactory(employeeSigningKey: "too-short");
        var shortKeyException = Record.Exception(() => shortKeyFactory.CreateClient());
        Assert.NotNull(shortKeyException);
        Assert.Contains(
            "Employee:SigningKey must contain at least 32 UTF-8 bytes",
            shortKeyException.ToString(),
            StringComparison.Ordinal);

        const string sharedKey = "a-shared-signing-key-that-is-at-least-32-bytes";
        using var sharedKeyFactory = CreateFactory(
            signingKey: sharedKey,
            employeeSigningKey: sharedKey);
        var sharedKeyException = Record.Exception(() => sharedKeyFactory.CreateClient());
        Assert.NotNull(sharedKeyException);
        Assert.Contains(
            "Employee:SigningKey must differ from Guest:SigningKey",
            sharedKeyException.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task DevelopmentSeederCreatesFourAccountsIdempotentlyWithOneRoleEach()
    {
        using var factory = CreateFactory();
        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<BsmsDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Employee>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Seed:DefaultPassword"] = ValidPassword
            })
            .Build();

        await DevelopmentDataSeeder.SeedAsync(
            dbContext,
            userManager,
            roleManager,
            configuration,
            NullLogger<BsmsDbContext>.Instance);
        await DevelopmentDataSeeder.SeedAsync(
            dbContext,
            userManager,
            roleManager,
            configuration,
            NullLogger<BsmsDbContext>.Instance);

        var expectedNames = new[]
        {
            "manager@bsms.local",
            "waiter1@bsms.local",
            "waiter2@bsms.local",
            "waiter3@bsms.local"
        };
        var employees = await dbContext.Users
            .Where(user => expectedNames.Contains(user.UserName!))
            .ToArrayAsync();
        Assert.Equal(4, employees.Length);
        foreach (var employee in employees)
        {
            var roles = await userManager.GetRolesAsync(employee);
            Assert.Single(roles);
            Assert.Contains(roles[0], new[] { EmployeeRoles.Waiter, EmployeeRoles.Manager });
        }
    }

    private GuestApiFactory CreateFactory(
        string? signingKey = null,
        DateTimeOffset? initialTime = null,
        string? employeeSigningKey = null)
    {
        return new GuestApiFactory(
            fixture.ConnectionString,
            signingKey,
            initialTime,
            employeeSigningKey);
    }

    private static async Task<Employee> CreateEmployeeAsync(
        GuestApiFactory factory,
        string userName,
        string displayName,
        string role,
        bool isActive = true)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Employee>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        if (!await roleManager.RoleExistsAsync(role))
        {
            var roleResult = await roleManager.CreateAsync(new IdentityRole<Guid>(role));
            Assert.True(roleResult.Succeeded, string.Join("; ", roleResult.Errors.Select(error => error.Description)));
        }

        var employee = new Employee
        {
            UserName = userName,
            Email = userName,
            EmailConfirmed = true,
            LockoutEnabled = true,
            DisplayName = displayName,
            IsActive = isActive
        };
        var createResult = await userManager.CreateAsync(employee, ValidPassword);
        Assert.True(
            createResult.Succeeded,
            string.Join("; ", createResult.Errors.Select(error => error.Description)));
        var roleAssignment = await userManager.AddToRoleAsync(employee, role);
        Assert.True(
            roleAssignment.Succeeded,
            string.Join("; ", roleAssignment.Errors.Select(error => error.Description)));
        return employee;
    }

    private static Task<HttpResponseMessage> LoginAsync(
        HttpClient client,
        string userName,
        string password)
    {
        return client.PostAsJsonAsync("/api/auth/login", new { userName, password });
    }

    private static Task<HttpResponseMessage> GetMeAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> GetGuestMenuAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/guest/menu");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    private static string CreateEmployeeTokenWithAnotherSigningKey(Guid employeeId)
    {
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, employeeId.ToString("D")),
            new Claim(JwtRegisteredClaimNames.Name, "Token Check"),
            new Claim(EmployeeTokenService.RoleClaim, EmployeeRoles.Manager)
        };
        var signingCredentials = new SigningCredentials(
            new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)),
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: EmployeeTokenService.Issuer,
            audience: EmployeeTokenService.Audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(15),
            signingCredentials: signingCredentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
