using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using BeverageService.Api.Models;
using BeverageService.Api.Services;
using BeverageService.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace BeverageService.Infrastructure.IntegrationTests;

[Collection(PostgreSqlCollection.Name)]
public sealed class GuestApiTests(PostgreSqlFixture fixture)
{
    [Fact]
    public async Task UnknownAndMalformedTableCodesReturnTheSameNotFoundResponse()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var malformedCode = await client.PostAsJsonAsync(
            "/api/guest/access",
            new { tableCode = "not-a-guid" });
        var unknownCode = await client.PostAsJsonAsync(
            "/api/guest/access",
            new { tableCode = Guid.NewGuid().ToString("D") });

        Assert.Equal(HttpStatusCode.NotFound, malformedCode.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownCode.StatusCode);
        Assert.Equal(
            await malformedCode.Content.ReadAsStringAsync(),
            await unknownCode.Content.ReadAsStringAsync());
        AssertProblemDetails(malformedCode);
    }

    [Fact]
    public async Task InvalidRequestBodyReturnsBadRequestProblemDetails()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        using var content = new StringContent("{", System.Text.Encoding.UTF8, "application/json");

        var response = await client.PostAsync("/api/guest/access", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertProblemDetails(response);
    }

    [Fact]
    public async Task KnownTableReturnsPreOrderTokenWithoutOpeningASession()
    {
        var table = Table.Create(NextTableNumber());
        await SaveAsync(table);
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/guest/access",
            new { tableCode = table.PublicCode.ToString("D") });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var access = await response.Content.ReadFromJsonAsync<GuestAccessResponse>();
        Assert.NotNull(access);
        Assert.Equal(table.Number, access.TableNumber);

        var token = new JwtSecurityTokenHandler().ReadJwtToken(access.AccessToken);
        Assert.Equal(GuestTokenService.Issuer, token.Issuer);
        Assert.Contains(GuestTokenService.Audience, token.Audiences);
        Assert.Equal(table.Id.ToString("D"), token.Claims.Single(c => c.Type == "tableId").Value);
        Assert.DoesNotContain(token.Claims, claim => claim.Type == "sessionId");
        Assert.Contains(token.Claims, claim => claim.Type == "iat");
        Assert.Contains(token.Claims, claim => claim.Type == "exp");
        Assert.DoesNotContain(token.Claims, claim => claim.Type == "nbf");
        Assert.InRange(
            GetTokenLifetime(token),
            TimeSpan.FromMinutes(14).Subtract(TimeSpan.FromSeconds(1)),
            TimeSpan.FromMinutes(15).Add(TimeSpan.FromSeconds(1)));
        Assert.InRange(
            access.ExpiresAt,
            factory.Clock.GetUtcNow().AddMinutes(14).AddSeconds(-1),
            factory.Clock.GetUtcNow().AddMinutes(15).AddSeconds(1));

        await using var dbContext = fixture.CreateDbContext();
        Assert.False(await dbContext.TableSessions.AnyAsync(
            session => session.TableId == table.Id));
    }

    [Fact]
    public void IssueWithSessionIdAddsClaimAndUsesTwelveHourLifetime()
    {
        using var factory = CreateFactory();
        var tokenService = factory.Services.GetRequiredService<GuestTokenService>();
        var tableId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();

        var issued = tokenService.Issue(tableId, sessionId);

        var token = new JwtSecurityTokenHandler().ReadJwtToken(issued.AccessToken);
        Assert.Equal(tableId.ToString("D"), token.Claims.Single(c => c.Type == "tableId").Value);
        Assert.Equal(sessionId.ToString("D"), token.Claims.Single(c => c.Type == "sessionId").Value);
        Assert.InRange(
            GetTokenLifetime(token),
            TimeSpan.FromHours(11).Subtract(TimeSpan.FromSeconds(1)),
            TimeSpan.FromHours(12).Add(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task MenuRequiresValidGuestAuthenticationAndReturnsProblemDetailsForFailures()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var noToken = await client.GetAsync("/api/guest/menu");
        var randomToken = await GetMenuWithTokenAsync(client, "not-a-jwt");
        var wrongSignatureToken = await GetMenuWithTokenAsync(
            client,
            CreateTokenWithAnotherSigningKey(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, randomToken.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongSignatureToken.StatusCode);
        AssertProblemDetails(noToken);
        AssertProblemDetails(randomToken);
        AssertProblemDetails(wrongSignatureToken);
    }

    [Fact]
    public async Task MenuRejectsTokenThatExpiredAccordingToSystemClock()
    {
        using var factory = CreateFactory(initialTime: DateTimeOffset.UtcNow.AddHours(-1));
        var tokenService = factory.Services.GetRequiredService<GuestTokenService>();
        var token = tokenService.Issue(Guid.NewGuid());
        using var client = factory.CreateClient();

        var response = await GetMenuWithTokenAsync(client, token.AccessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AssertProblemDetails(response);
    }

    [Fact]
    public async Task MenuReturnsOnlyAvailableDrinksWithCurrentDatabasePrices()
    {
        var table = Table.Create(NextTableNumber());
        var available = Drink.Create("Sparkling water", 3.25m);
        var unavailable = Drink.Create("Cola", 3.50m, isAvailable: false);
        await SaveAsync(table, available, unavailable);
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var token = await GetAccessTokenAsync(client, table.PublicCode);

        var firstMenu = await GetMenuWithTokenAsync(client, token);
        Assert.Equal(HttpStatusCode.OK, firstMenu.StatusCode);
        var firstItems = await firstMenu.Content.ReadFromJsonAsync<MenuDrinkResponse[]>();
        var availableItem = Assert.Single(firstItems!, item => item.Id == available.Id);
        Assert.Equal(available.Name, availableItem.Name);
        Assert.Equal(available.UnitPrice, availableItem.UnitPrice);
        Assert.DoesNotContain(firstItems!, item => item.Id == unavailable.Id);

        await using (var dbContext = fixture.CreateDbContext())
        {
            var drink = await dbContext.Drinks.SingleAsync(item => item.Id == available.Id);
            drink.SetAvailability(false);
            await dbContext.SaveChangesAsync();
        }

        var secondMenu = await GetMenuWithTokenAsync(client, token);
        var secondItems = await secondMenu.Content.ReadFromJsonAsync<MenuDrinkResponse[]>();
        Assert.DoesNotContain(secondItems!, item => item.Id == available.Id);
    }

    [Fact]
    public void ApplicationDoesNotStartWithASigningKeyShorterThanThirtyTwoBytes()
    {
        using var factory = CreateFactory("too-short");

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(exception);
        Assert.Contains(
            "Guest:SigningKey must contain at least 32 UTF-8 bytes",
            exception.ToString(),
            StringComparison.Ordinal);
    }

    private GuestApiFactory CreateFactory(
        string? signingKey = null,
        DateTimeOffset? initialTime = null)
    {
        return new GuestApiFactory(fixture.ConnectionString, signingKey, initialTime);
    }

    private async Task SaveAsync(params object[] entities)
    {
        await using var dbContext = fixture.CreateDbContext();
        dbContext.AddRange(entities);
        await dbContext.SaveChangesAsync();
    }

    private static async Task<string> GetAccessTokenAsync(HttpClient client, Guid tableCode)
    {
        var response = await client.PostAsJsonAsync(
            "/api/guest/access",
            new { tableCode = tableCode.ToString("D") });
        response.EnsureSuccessStatusCode();
        var access = await response.Content.ReadFromJsonAsync<GuestAccessResponse>();
        return access!.AccessToken;
    }

    private static Task<HttpResponseMessage> GetMenuWithTokenAsync(HttpClient client, string token)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.GetAsync("/api/guest/menu");
    }

    private static string CreateTokenWithAnotherSigningKey(Guid tableId)
    {
        var now = DateTime.UtcNow;
        var claims = new[]
        {
            new Claim("tableId", tableId.ToString("D")),
            new Claim("iat", new DateTimeOffset(now).ToUnixTimeSeconds().ToString())
        };
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)),
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            GuestTokenService.Issuer,
            GuestTokenService.Audience,
            claims,
            notBefore: null,
            expires: now.AddMinutes(15),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static void AssertProblemDetails(HttpResponseMessage response)
    {
        Assert.Contains(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType ?? string.Empty,
            StringComparison.OrdinalIgnoreCase);
    }

    private static TimeSpan GetTokenLifetime(JwtSecurityToken token)
    {
        var issuedAt = long.Parse(
            token.Claims.Single(claim => claim.Type == "iat").Value,
            System.Globalization.CultureInfo.InvariantCulture);
        var expiresAt = long.Parse(
            token.Claims.Single(claim => claim.Type == "exp").Value,
            System.Globalization.CultureInfo.InvariantCulture);
        return TimeSpan.FromSeconds(expiresAt - issuedAt);
    }

    private static int NextTableNumber()
    {
        return Random.Shared.Next(1, int.MaxValue);
    }
}
