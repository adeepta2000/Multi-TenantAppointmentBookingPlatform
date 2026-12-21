using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Slotly.Application.Identity;

namespace Slotly.Api.Security;

/// <summary>
/// Mints Slotly access tokens. Tenant tokens: 15 minutes, tenant audience, tenant type, tenant key.
/// Platform tokens: 15 minutes, platform audience, platform type, platform key, and never a tenant claim.
/// Impersonation tokens are tenant tokens that expire with their session and carry the
/// <see cref="SlotlyClaims.ImpersonationSession"/> claim.
/// </summary>
public sealed class JwtAccessTokenIssuer(JwtSettings settings, TimeProvider clock) : IAccessTokenIssuer
{
    public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(15);

    private static readonly JsonWebTokenHandler Handler = new() { SetDefaultTimesOnTokenCreation = false };

    public TimeSpan TenantTokenLifetime => AccessTokenLifetime;

    public IssuedAccessToken IssueTenantToken(TenantAccessTokenRequest request)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var claims = new Dictionary<string, object>
        {
            [SlotlyClaims.Subject] = request.UserPublicId,
            [SlotlyClaims.TenantPublicId] = request.TenantPublicId,
            [SlotlyClaims.Email] = request.Email,
            [SlotlyClaims.Name] = request.DisplayName,
            [SlotlyClaims.TokenId] = Guid.NewGuid().ToString("N"),
            [SlotlyClaims.Role] = request.Roles.ToArray(),
            [SlotlyClaims.Permission] = request.Permissions.ToArray(),
        };

        var expires = now + AccessTokenLifetime;
        if (request.Impersonation is { } impersonation)
        {
            claims[SlotlyClaims.ImpersonationSession] = impersonation.SessionPublicId;
            claims[SlotlyClaims.ImpersonatedBy] = impersonation.PlatformUserPublicId;

            // Time-limited by the session, and not refreshable: no refresh token is ever issued for it.
            expires = impersonation.ExpiresAtUtc;
        }

        return Sign(claims, settings.TenantAudience, SlotlyTokenTypes.Tenant, settings.TenantKey, now, expires);
    }

    public IssuedAccessToken IssuePlatformToken(PlatformAccessTokenRequest request)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var claims = new Dictionary<string, object>
        {
            [SlotlyClaims.Subject] = request.UserPublicId,
            [SlotlyClaims.Email] = request.Email,
            [SlotlyClaims.Name] = request.DisplayName,
            [SlotlyClaims.TokenId] = Guid.NewGuid().ToString("N"),
            [SlotlyClaims.PlatformRole] = request.Role.ToString(),
        };

        return Sign(claims, settings.PlatformAudience, SlotlyTokenTypes.Platform, settings.PlatformKey, now, now + AccessTokenLifetime);
    }

    private IssuedAccessToken Sign(Dictionary<string, object> claims, string audience, string tokenType, byte[] key, DateTime now, DateTime expires)
    {
        var token = Handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = settings.Issuer,
            Audience = audience,
            TokenType = tokenType,
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            Claims = claims,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256),
        });

        return new IssuedAccessToken(token, expires);
    }
}
