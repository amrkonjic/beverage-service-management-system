using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using BeverageService.Api.Models;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace BeverageService.Api.Services;

public sealed class GuestTokenService
{
    public const string AuthenticationScheme = "Guest";
    public const string AuthorizationPolicy = "Guest";
    public const string Issuer = "BeverageService.Api.Guest";
    public const string Audience = "BeverageService.Guest";
    public const string TableIdClaim = "tableId";
    public const string SessionIdClaim = "sessionId";
    public const string IssuedAtClaim = JwtRegisteredClaimNames.Iat;

    private readonly GuestTokenOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly SigningCredentials _signingCredentials;

    public GuestTokenService(
        IOptions<GuestTokenOptions> options,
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
                "Guest:SigningKey must contain at least 32 UTF-8 bytes. Set it with dotnet user-secrets.");
        }

        _signingCredentials = new SigningCredentials(
            new SymmetricSecurityKey(keyBytes),
            SecurityAlgorithms.HmacSha256);
    }

    public GuestTokenResponse Issue(Guid tableId, Guid? sessionId = null)
    {
        return IssueToken(tableId, sessionId, _timeProvider.GetUtcNow());
    }

    public GuestTokenResponse IssueSessionToken(Guid tableId, Guid sessionId)
    {
        return Issue(tableId, sessionId);
    }

    public GuestTokenResponse IssueSessionToken(
        Guid tableId,
        Guid sessionId,
        DateTimeOffset issuedAt)
    {
        return IssueToken(tableId, sessionId, issuedAt);
    }

    public TokenValidationParameters CreateValidationParameters()
    {
        return new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = _signingCredentials.Key,
            ValidateIssuer = true,
            ValidIssuer = Issuer,
            ValidateAudience = true,
            ValidAudience = Audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    }

    public static bool TryGetAccess(ClaimsPrincipal principal, out GuestTokenAccess? access)
    {
        access = null;
        var tableIdText = principal.FindFirst(TableIdClaim)?.Value;
        var issuedAtText = principal.FindFirst(IssuedAtClaim)?.Value;

        if (!Guid.TryParse(tableIdText, out var tableId)
            || !long.TryParse(issuedAtText, out var issuedAt))
        {
            return false;
        }

        Guid? sessionId = null;
        var sessionIdText = principal.FindFirst(SessionIdClaim)?.Value;
        if (sessionIdText is not null)
        {
            if (!Guid.TryParse(sessionIdText, out var parsedSessionId))
            {
                return false;
            }

            sessionId = parsedSessionId;
        }

        try
        {
            access = new GuestTokenAccess(
                tableId,
                sessionId,
                DateTimeOffset.FromUnixTimeSeconds(issuedAt));
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private GuestTokenResponse IssueToken(
        Guid tableId,
        Guid? sessionId,
        DateTimeOffset issuedAt)
    {
        var lifetime = sessionId.HasValue
            ? TimeSpan.FromHours(_options.SessionTokenHours)
            : TimeSpan.FromMinutes(_options.PreOrderTokenMinutes);
        var expiresAt = issuedAt.Add(lifetime);
        var claims = new List<Claim>
        {
            new(TableIdClaim, tableId.ToString("D")),
            new(
                IssuedAtClaim,
                issuedAt.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture),
                ClaimValueTypes.Integer64)
        };

        if (sessionId.HasValue)
        {
            claims.Add(new Claim(SessionIdClaim, sessionId.Value.ToString("D")));
        }

        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims: claims,
            notBefore: null,
            expires: expiresAt.UtcDateTime,
            signingCredentials: _signingCredentials);

        return new GuestTokenResponse(
            new JwtSecurityTokenHandler().WriteToken(token),
            expiresAt);
    }
}

public sealed record GuestTokenAccess(
    Guid TableId,
    Guid? SessionId,
    DateTimeOffset IssuedAt);
