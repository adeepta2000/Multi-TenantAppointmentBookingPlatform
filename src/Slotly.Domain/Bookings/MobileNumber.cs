using Slotly.Domain.Common;
using Slotly.Domain.Tenancy;

namespace Slotly.Domain.Bookings;

/// <summary>
/// Customers are recognised by their mobile number (BR-16), so one number has one spelling: E.164. Without this
/// "01711-000001" and "+880 1711 000001" would be two customers with half a history each.
/// </summary>
public static class MobileNumber
{
    public const int MaxLength = 16; // "+" and at most 15 digits
    private const int MinDigits = 8;
    private const int MinNationalDigits = 9;

    /// <param name="timeZoneId">The location's zone: it tells which country a number without a country code belongs to.</param>
    public static string Normalize(string? phone, string timeZoneId)
    {
        var typed = phone?.Trim() ?? string.Empty;
        if (typed.Any(c => !char.IsAsciiDigit(c) && c is not ('+' or ' ' or '-' or '(' or ')' or '.')) || typed.LastIndexOf('+') > 0)
        {
            throw Invalid();
        }

        var digits = new string(typed.Where(char.IsAsciiDigit).ToArray());
        if (typed.StartsWith('+'))
        {
            return Checked(digits);
        }

        if (digits.StartsWith("00", StringComparison.Ordinal))
        {
            return Checked(digits[2..]);
        }

        if (RegionDefaults.ForTimeZone(timeZoneId).CallingCode is not { } code)
        {
            throw new DomainException("customer.phone_country", "Start the mobile number with + and the country code.");
        }

        // The country code typed without its plus: "8801711000001".
        return digits.StartsWith(code, StringComparison.Ordinal) && digits.Length >= code.Length + MinNationalDigits
            ? Checked(digits)
            : Checked(code + (digits.StartsWith('0') ? digits[1..] : digits));
    }

    private static string Checked(string digits) =>
        digits.Length is >= MinDigits and < MaxLength && digits[0] != '0' ? "+" + digits : throw Invalid();

    private static DomainException Invalid() => new("customer.phone", "A valid mobile number is required.");
}
