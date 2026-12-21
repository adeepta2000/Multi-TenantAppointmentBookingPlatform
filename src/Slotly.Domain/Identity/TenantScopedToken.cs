using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Identity;

/// <summary>
/// Opaque bearer secrets that belong to one tenant: refresh tokens and invitation tokens.
/// <para>
/// Format: <c>{tenantPublicId}.{secret}</c>, where the secret is 256 random bits in base64url. The tenant
/// public id is not a secret; it lets the server resolve the tenant FIRST and then look the token up
/// under that tenant's query filter, so no lookup ever needs to span tenants. Only a SHA-256 hash of the
/// whole token is stored. A fast hash is right: the secret is 256 random bits, so there is nothing to
/// brute-force.
/// </para>
/// </summary>
public static class TenantScopedToken
{
    public const int SecretBytes = 32;
    public const int HashLength = 32;

    private static readonly int SecretLength = Base64Url.GetEncodedLength(SecretBytes);

    public static int Length { get; } = PublicIds.Length + 1 + SecretLength;

    public static string Create(string tenantPublicId)
    {
        if (!PublicIds.IsValid(tenantPublicId))
        {
            throw new ArgumentException("A tenant public id (ULID) is required.", nameof(tenantPublicId));
        }

        return tenantPublicId + "." + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(SecretBytes));
    }

    /// <summary>
    /// Reads the tenant public id from a presented token. False for anything not shaped like a Slotly
    /// token, so malformed input never reaches the cache or the database.
    /// </summary>
    public static bool TryGetTenant(string? presented, out string tenantPublicId)
    {
        tenantPublicId = string.Empty;
        if (presented is null || presented.Length != Length || presented[PublicIds.Length] != '.')
        {
            return false;
        }

        var tenant = presented[..PublicIds.Length];
        var secret = presented.AsSpan(PublicIds.Length + 1);
        if (!PublicIds.IsValid(tenant) || !Base64Url.IsValid(secret, out var decodedLength) || decodedLength != SecretBytes)
        {
            return false;
        }

        tenantPublicId = tenant;
        return true;
    }

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
