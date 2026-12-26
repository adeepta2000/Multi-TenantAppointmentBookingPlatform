using System.Security.Cryptography;

namespace Slotly.Domain.Bookings;

/// <summary>
/// The reference people read out on the phone: <c>NAD-4K7X</c>. Not a secret and not an id: URLs use the public id,
/// and the customer's link uses the manage token.
/// </summary>
public static class BookingReference
{
    public const int MaxLength = 20;
    private const int PrefixLength = 3;

    // Crockford base32: no I, L, O or U to mishear or misread.
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <param name="tenantSlug">Its first letters become the prefix.</param>
    /// <param name="attempt">How many references were already taken: later attempts are longer, so a busy business never runs out.</param>
    public static string Create(string tenantSlug, int attempt = 0)
    {
        ArgumentNullException.ThrowIfNull(tenantSlug);
        var prefix = new string(tenantSlug.Where(char.IsAsciiLetterOrDigit).Take(PrefixLength).ToArray()).ToUpperInvariant();
        return $"{prefix}-{RandomNumberGenerator.GetString(Alphabet, 4 + attempt)}";
    }
}
