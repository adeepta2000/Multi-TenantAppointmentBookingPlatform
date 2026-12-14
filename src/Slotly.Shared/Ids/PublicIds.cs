using System.Security.Cryptography;

namespace Slotly.Shared.Ids;

/// <summary>
/// Public-facing identifiers are ULIDs stored as CHAR(26). Internal BIGINT keys never leave the API;
/// URLs, the widget, the public API and webhooks use these instead.
/// </summary>
public static class PublicIds
{
    public const int Length = 26;

    // Crockford base32: no I, L, O, U.
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const long MaxTimestampMs = (1L << 48) - 1;

    /// <summary>Creates a new ULID: 48-bit millisecond timestamp followed by 80 random bits.</summary>
    /// <param name="nowUtc">The current instant, from an injected clock. The caller never reads the system clock here.</param>
    public static string NewUlid(DateTimeOffset nowUtc)
    {
        var timestamp = nowUtc.ToUnixTimeMilliseconds();
        if (timestamp < 0 || timestamp > MaxTimestampMs)
        {
            throw new ArgumentOutOfRangeException(nameof(nowUtc), "Timestamp is outside the ULID range.");
        }

        Span<byte> random = stackalloc byte[10];
        RandomNumberGenerator.Fill(random);

        UInt128 value = (UInt128)(ulong)timestamp << 80;
        for (var i = 0; i < random.Length; i++)
        {
            value |= (UInt128)random[i] << (8 * (9 - i));
        }

        Span<char> chars = stackalloc char[Length];
        for (var i = Length - 1; i >= 0; i--)
        {
            chars[i] = Alphabet[(int)(value & 0x1F)];
            value >>= 5;
        }

        return new string(chars);
    }

    /// <summary>True when <paramref name="value"/> is a canonical (upper-case) ULID.</summary>
    public static bool IsValid(string? value)
    {
        if (value is null || value.Length != Length || value[0] > '7')
        {
            return false;
        }

        foreach (var c in value)
        {
            if (!Alphabet.Contains(c, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
