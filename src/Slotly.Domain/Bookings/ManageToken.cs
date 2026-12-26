using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Slotly.Domain.Bookings;

/// <summary>
/// The secret in a customer's "manage my booking" link (FR-5.7): 256 random bits in base64url. Whoever holds it may
/// move or cancel that one booking, so only a SHA-256 hash is stored. A fast hash is right: there is nothing to
/// brute-force. It names no tenant, because the link is on the tenant's own host.
/// </summary>
public static class ManageToken
{
    public const int SecretBytes = 32;

    /// <summary>The hash as stored: hex.</summary>
    public const int HashLength = 64;

    private static readonly int Length = Base64Url.GetEncodedLength(SecretBytes);

    public static string Create() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(SecretBytes));

    /// <summary>False for anything not shaped like a token, so malformed input never reaches the database.</summary>
    public static bool IsWellFormed(string? presented) =>
        presented?.Length == Length && Base64Url.IsValid(presented, out var decoded) && decoded == SecretBytes;

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
