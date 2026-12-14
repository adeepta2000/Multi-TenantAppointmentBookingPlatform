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
    /// <summary>A genuine token for a user of <paramref name="tenantPublicId"/>.</summary>
    public static string For(string tenantPublicId, string subject = "user-of-a") =>
        Sign(Claims(tenantPublicId, subject), SlotlyApiFactory.SigningKey);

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
            NotBefore = now.AddMinutes(-1),
            IssuedAt = now,
            Expires = now.AddMinutes(15),
            Claims = claims,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256),
        });
    }
}
