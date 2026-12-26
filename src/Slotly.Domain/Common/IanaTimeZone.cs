using System.Text.RegularExpressions;

namespace Slotly.Domain.Common;

/// <summary>
/// Time zones are IANA ids (<c>Asia/Dhaka</c>, <c>Europe/London</c>): never a fixed offset and never a
/// Windows zone name (BR-06, spec §2.4).
/// </summary>
public static partial class IanaTimeZone
{
    public const int MaxLength = 60;

    public static string Validate(string? timeZoneId)
    {
        var id = timeZoneId?.Trim();
        if (string.IsNullOrEmpty(id) || id.Length > MaxLength)
        {
            throw new DomainException("timezone.required", "A time zone id is required (IANA, e.g. 'Asia/Dhaka').");
        }

        // A Windows id ("Bangladesh Standard Time") or an offset ("+06:00") has no IANA -> Windows mapping.
        if (!TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out _) || !TimeZoneInfo.TryFindSystemTimeZoneById(id, out _))
        {
            throw new DomainException("timezone.not_iana", $"'{id}' is not an IANA time zone id.");
        }

        // Etc/GMT+N zones are fixed offsets in IANA clothing: a business never lives in one.
        if (FixedOffsetZone().IsMatch(id))
        {
            throw new DomainException("timezone.fixed_offset", $"'{id}' is a fixed-offset zone. Use the location's region zone.");
        }

        return id;
    }

    /// <summary>
    /// The zone a CUSTOMER reads times in, as their browser names it. Unlike a location's zone it may be a
    /// fixed-offset one: it only formats times, nothing recurs in it.
    /// </summary>
    public static TimeZoneInfo Find(string timeZoneId) =>
        timeZoneId?.Length is > 0 and <= MaxLength
        && TimeZoneInfo.TryConvertIanaIdToWindowsId(timeZoneId, out _)
        && TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var zone)
            ? zone
            : throw new DomainException("timezone.not_iana", $"'{timeZoneId}' is not an IANA time zone id.");

    /// <summary>Today's date on the calendar of <paramref name="timeZoneId"/>: at 20:00 UTC it is already tomorrow in Dhaka.</summary>
    public static DateOnly LocalDate(string timeZoneId, DateTimeOffset nowUtc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, TimeZoneInfo.FindSystemTimeZoneById(timeZoneId)).DateTime);

    /// <summary>The wall-clock reading in <paramref name="timeZoneId"/> at a UTC instant.</summary>
    public static DateTime ToLocal(string timeZoneId, DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.FindSystemTimeZoneById(timeZoneId));

    [GeneratedRegex(@"^Etc/GMT[+-]\d{1,2}$", RegexOptions.CultureInvariant)]
    private static partial Regex FixedOffsetZone();
}
