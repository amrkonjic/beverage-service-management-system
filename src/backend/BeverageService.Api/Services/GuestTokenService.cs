using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using BeverageService.Api.Models;
using Microsoft.IdentityModel.Tokens;

namespace BeverageService.Api.Services;

public sealed class GuestTokenService
{
    public const string TableIdClaim = "tableId";
    public const string SessionIdClaim = "sessionId";
    public const string TokenTypeClaim = "guestTokenType";
    public const string IssuedAtClaim = "issuedAtUnixMilliseconds";

    private readonly SigningCredentials _signingCredentials;
    private readonly string _issuer;
    private readonly string _audience;
    private readonly TimeSpan _lifetime;

    public GuestTokenService(IConfiguration configuration)
    {
        var key = configuration["Authentication:JwtKey"];
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidOperationException(
                "The JWT signing key is missing. Configure Authentication:JwtKey with user-secrets.");
        }

        var keyBytes = Encoding.UTF8.GetBytes(key);
        if (keyBytes.Length < 32)
        {
            throw new InvalidOperationException(
                "The JWT signing key must contain at least 32 UTF-8 bytes.");
        }

        _issuer = configuration["Authentication:Issuer"]
            ?? throw new InvalidOperationException("Authentication:Issuer is not configured.");
        _audience = configuration["Authentication:Audience"]
            ?? throw new InvalidOperationException("Authentication:Audience is not configured.");

        if (!int.TryParse(
                configuration["GuestTokens:LifetimeMinutes"],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var lifetimeMinutes)
            || lifetimeMinutes <= 0)
        {
            throw new InvalidOperationException(
                "GuestTokens:LifetimeMinutes must be a positive integer.");
        }

        _lifetime = TimeSpan.FromMinutes(lifetimeMinutes);
        _signingCredentials = new SigningCredentials(
            new SymmetricSecurityKey(keyBytes),
            SecurityAlgorithms.HmacSha256);
    }

    public GuestTokenResponse IssueTableToken(Guid tableId)
    {
        return IssueToken(tableId, sessionId: null);
    }

    public GuestTokenResponse IssueSessionToken(Guid tableId, Guid sessionId)
    {
        return IssueToken(tableId, sessionId);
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
            ValidIssuer = _issuer,
            ValidateAudience = true,
            ValidAudience = _audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.Zero
        };
    }

    public static bool TryGetAccess(ClaimsPrincipal principal, out GuestTokenAccess? access)
    {
        access = null;
        var tableIdText = principal.FindFirst(TableIdClaim)?.Value;
        var tokenType = principal.FindFirst(TokenTypeClaim)?.Value;
        var issuedAtText = principal.FindFirst(IssuedAtClaim)?.Value;

        if (!Guid.TryParse(tableIdText, out var tableId)
            || !long.TryParse(issuedAtText, NumberStyles.None, CultureInfo.InvariantCulture, out var issuedAt)
            || (tokenType != "table" && tokenType != "session"))
        {
            return false;
        }

        Guid? sessionId = null;
        if (tokenType == "session")
        {
            if (!Guid.TryParse(principal.FindFirst(SessionIdClaim)?.Value, out var parsedSessionId))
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
                DateTimeOffset.FromUnixTimeMilliseconds(issuedAt));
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
        DateTimeOffset? requestedIssuedAt = null)
    {
        var issuedAt = requestedIssuedAt.HasValue
            ? DateTimeOffset.FromUnixTimeMilliseconds(requestedIssuedAt.Value.ToUnixTimeMilliseconds())
            : DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(
            issuedAt.ToUnixTimeSeconds() + (long)_lifetime.TotalSeconds);
        var claims = new List<Claim>
        {
            new(TableIdClaim, tableId.ToString("D")),
            new(TokenTypeClaim, sessionId.HasValue ? "session" : "table"),
            new(IssuedAtClaim, issuedAt.ToUnixTimeMilliseconds()
                .ToString(CultureInfo.InvariantCulture))
        };

        if (sessionId.HasValue)
        {
            claims.Add(new Claim(SessionIdClaim, sessionId.Value.ToString("D")));
        }

        var token = new JwtSecurityToken(
            _issuer,
            _audience,
            claims,
            issuedAt.UtcDateTime,
            expiresAt.UtcDateTime,
            _signingCredentials);

        return new GuestTokenResponse(
            new JwtSecurityTokenHandler().WriteToken(token),
            expiresAt);
    }
}

public sealed record GuestTokenAccess(
    Guid TableId,
    Guid? SessionId,
    DateTimeOffset IssuedAt);
