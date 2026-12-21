using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Slotly.Api.Security;

namespace Slotly.IntegrationTests.Support;

/// <summary>
/// Access tokens for the tests: genuine ones (signed with the key the API trusts), and the forgeries an
/// attacker holding a genuine Tenant A token would try.
/// </summary>
public static class TestTokens
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> DefaultSubjects = new(StringComparer.Ordinal);

    /// <summary>The seeded user a tenant's tokens name when a test does not pick one (its owner).</summary>
    public static void RegisterDefaultSubject(string tenantPublicId, string userPublicId) => DefaultSubjects[tenantPublicId] = userPublicId;

    /// <summary>
    /// A genuine token for a user of <paramref name="tenantPublicId"/>: by default the tenant's seeded owner,
    /// since the API refuses tokens whose subject is not an active user of that tenant. It carries no
    /// permission claims: permission tests sign in for real instead.
    /// </summary>
    public static string For(string tenantPublicId, string? subject = null) =>
        Sign(Claims(tenantPublicId, subject ?? DefaultSubjects.GetValueOrDefault(tenantPublicId, "no-such-user")), SlotlyApiFactory.SigningKey);

    /// <summary>Forgery: tenant claims and the tenant audience and type, but signed with the PLATFORM key.</summary>
    public static string TenantClaimsSignedWithPlatformKey(string tenantPublicId, string subject) =>
        Sign(Claims(tenantPublicId, subject), SlotlyApiFactory.PlatformSigningKey);

    /// <summary>
    /// A token shaped as a platform token (platform type and audience, platform role claim), signed with
    /// <paramref name="key"/>. With the platform key it is genuine; with the tenant key it is a forgery.
    /// </summary>
    public static string PlatformShaped(string subject, byte[] key, string audience = SlotlyApiFactory.PlatformAudience, string role = "SuperAdmin") =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = SlotlyApiFactory.Issuer,
            Audience = audience,
            TokenType = SlotlyTokenTypes.Platform,
            NotBefore = DateTime.UtcNow.AddMinutes(-1),
            IssuedAt = DateTime.UtcNow,
            Expires = DateTime.UtcNow.AddMinutes(15),
            Claims = new Dictionary<string, object> { [SlotlyClaims.Subject] = subject, [SlotlyClaims.PlatformRole] = role },
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256),
        });

    /// <summary>Forgery: tenant type and claims, signed with the tenant key, but addressed to the PLATFORM audience.</summary>
    public static string TenantTokenForPlatformAudience(string tenantPublicId, string subject) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = SlotlyApiFactory.Issuer,
            Audience = SlotlyApiFactory.PlatformAudience,
            TokenType = SlotlyTokenTypes.Tenant,
            NotBefore = DateTime.UtcNow.AddMinutes(-1),
            IssuedAt = DateTime.UtcNow,
            Expires = DateTime.UtcNow.AddMinutes(15),
            Claims = Claims(tenantPublicId, subject),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(SlotlyApiFactory.SigningKey), SecurityAlgorithms.HmacSha256),
        });

    /// <summary>A genuine token with no tenant claim at all.</summary>
    public static string WithoutTenantClaim(string subject = "user-without-tenant") =>
        Sign(new Dictionary<string, object> { [SlotlyClaims.Subject] = subject }, SlotlyApiFactory.SigningKey);

    /// <summary>
    /// Forgery 1: take a genuine token and rewrite its tenant claim, keeping the original signature.
    /// </summary>
    public static string TamperedTenantClaim(string genuineToken, string forgedTenantPublicId)
    {
        var parts = genuineToken.Split('.');
        var payload = JsonNode.Parse(Base64UrlEncoder.Decode(parts[1]))!;
        payload[SlotlyClaims.TenantPublicId] = forgedTenantPublicId;
        parts[1] = Base64UrlEncoder.Encode(payload.ToJsonString());
        return string.Join('.', parts);
    }

    /// <summary>Forgery 2: a well-formed token with the forged claim, signed with the attacker's own key.</summary>
    public static string SignedWithAttackerKey(string forgedTenantPublicId) =>
        Sign(Claims(forgedTenantPublicId, "attacker"), RandomNumberGenerator.GetBytes(32));

    /// <summary>Forgery 3: an unsigned token (<c>alg: none</c>) with the forged claim.</summary>
    public static string Unsigned(string forgedTenantPublicId)
    {
        var header = Base64UrlEncoder.Encode("""{"alg":"none","typ":"JWT"}""");
        var now = DateTimeOffset.UtcNow;
        var payload = new JsonObject
        {
            [SlotlyClaims.Subject] = "attacker",
            [SlotlyClaims.TenantPublicId] = forgedTenantPublicId,
            ["iss"] = SlotlyApiFactory.Issuer,
            ["aud"] = SlotlyApiFactory.Audience,
            ["nbf"] = now.AddMinutes(-1).ToUnixTimeSeconds(),
            ["exp"] = now.AddMinutes(15).ToUnixTimeSeconds(),
        };
        return $"{header}.{Base64UrlEncoder.Encode(payload.ToJsonString())}.";
    }

    private static Dictionary<string, object> Claims(string tenantPublicId, string subject) => new()
    {
        [SlotlyClaims.Subject] = subject,
        [SlotlyClaims.TenantPublicId] = tenantPublicId,
    };

    private static string Sign(Dictionary<string, object> claims, byte[] key)
    {
        var now = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = SlotlyApiFactory.Issuer,
            Audience = SlotlyApiFactory.Audience,
            TokenType = SlotlyTokenTypes.Tenant,
            NotBefore = now.AddMinutes(-1),
            IssuedAt = now,
            Expires = now.AddMinutes(15),
            Claims = claims,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256),
        });
    }
}
