using System.Security.Cryptography;
using System.Text;
using Slotly.Domain.Common;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Tenancy;

/// <summary>
/// A tenant's API key, presented in the <c>X-Api-Key</c> header. Step 3 of tenant resolution (spec §2.2):
/// the key alone identifies the tenant.
/// <para>
/// Plaintext format: <c>slk_{8-char handle}_{40-char secret}</c>. Only <see cref="KeyPrefix"/>
/// (<c>slk_{handle}</c>, the lookup handle, not a secret) and a SHA-256 hash of the whole key are stored;
/// the plaintext is shown once at issue and never persisted. A fast hash is right here: the secret is
/// 200 random bits, so there is nothing to brute-force, and verification runs on every request.
/// </para>
/// <para>
/// Phase 1 carries only what resolution needs. Scopes, last-used tracking and the issue/revoke
/// endpoints arrive with the public API (phase 12).
/// </para>
/// </summary>
public sealed class ApiKey : AuditableEntity, ITenantEntity
{
    public const string Scheme = "slk_";
    public const int HandleLength = 8;
    public const int SecretLength = 40;
    public const int KeyPrefixLength = 12; // "slk_" + handle
    public const int PlaintextLength = KeyPrefixLength + 1 + SecretLength;
    public const int HashLength = 32;
    public const int MaxNameLength = 100;

    // Crockford base32, lower-case: unambiguous and URL/header safe.
    private const string Alphabet = "0123456789abcdefghjkmnpqrstvwxyz";

    private ApiKey()
    {
    }

    public long TenantId { get; set; }
    public string PublicId { get; private set; } = null!;
    public string Name { get; private set; } = null!;

    /// <summary><c>slk_{handle}</c>. Unique across the platform: it is how a presented key finds its row.</summary>
    public string KeyPrefix { get; private set; } = null!;

    /// <summary>SHA-256 of the full plaintext key.</summary>
    public byte[] KeyHash { get; private set; } = null!;

    public DateTime? ExpiresAtUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }

    /// <summary>Issues a new key. The returned plaintext is the only copy: show it once, never store it.</summary>
    public static (ApiKey Key, string Plaintext) Issue(string name, DateTimeOffset nowUtc, DateTime? expiresAtUtc = null)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxNameLength)
        {
            throw new DomainException("api_key.name", $"An API key name is required and at most {MaxNameLength} characters.");
        }

        if (expiresAtUtc is { Kind: not DateTimeKind.Utc })
        {
            throw new DomainException("api_key.expiry_utc", "ExpiresAtUtc must be a UTC instant.");
        }

        var prefix = Scheme + RandomText(HandleLength);
        var plaintext = $"{prefix}_{RandomText(SecretLength)}";

        var key = new ApiKey
        {
            PublicId = PublicIds.NewUlid(nowUtc),
            Name = trimmed,
            KeyPrefix = prefix,
            KeyHash = Hash(plaintext),
            ExpiresAtUtc = expiresAtUtc,
        };

        return (key, plaintext);
    }

    public void Revoke(DateTime nowUtc) => RevokedAtUtc ??= nowUtc;

    /// <summary>
    /// Extracts the lookup prefix from a presented key, or returns false when the value is not shaped
    /// like a Slotly key (so malformed input never reaches the cache or the database).
    /// </summary>
    public static bool TryGetPrefix(string? presented, out string keyPrefix)
    {
        keyPrefix = string.Empty;
        if (presented is null
            || presented.Length != PlaintextLength
            || !presented.StartsWith(Scheme, StringComparison.Ordinal)
            || presented[KeyPrefixLength] != '_')
        {
            return false;
        }

        for (var i = Scheme.Length; i < presented.Length; i++)
        {
            if (i != KeyPrefixLength && !Alphabet.Contains(presented[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        keyPrefix = presented[..KeyPrefixLength];
        return true;
    }

    public static byte[] Hash(string plaintext) => SHA256.HashData(Encoding.UTF8.GetBytes(plaintext));

    /// <summary>Constant-time check of a presented key against a stored hash, plus revocation and expiry.</summary>
    public static bool Verify(string presented, byte[] storedHash, DateTime? expiresAtUtc, DateTime? revokedAtUtc, DateTime nowUtc) =>
        revokedAtUtc is null
        && (expiresAtUtc is null || expiresAtUtc > nowUtc)
        && CryptographicOperations.FixedTimeEquals(Hash(presented), storedHash);

    private static string RandomText(int length)
    {
        Span<char> chars = stackalloc char[length];
        for (var i = 0; i < length; i++)
        {
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        }

        return new string(chars);
    }
}
