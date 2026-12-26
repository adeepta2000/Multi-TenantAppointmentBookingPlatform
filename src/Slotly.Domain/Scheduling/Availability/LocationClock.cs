using Slotly.Domain.Common;

namespace Slotly.Domain.Scheduling.Availability;

/// <summary>
/// The one place local wall-clock time becomes UTC (BR-06, spec §2.4), in a location's IANA zone. The two DST
/// cases (BR-07) are handled here explicitly; <c>TimeZoneInfo.ConvertTimeToUtc</c> would throw on the first and
/// silently pick the LATER instant on the second.
/// </summary>
public sealed class LocationClock
{
    private readonly TimeZoneInfo _zone;

    /// <param name="timeZoneId">IANA id. .NET resolves these on every platform through ICU, Windows included.</param>
    public LocationClock(string timeZoneId) => _zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);

    /// <summary>
    /// The instant of a local time, or null when that local time does not exist (spring forward). A local time
    /// that occurs twice (fall back) is its FIRST occurrence.
    /// </summary>
    public DateTime? ToUtc(DateTime local)
    {
        if (_zone.IsInvalidTime(local))
        {
            return null;
        }

        // The larger offset is further ahead of UTC, so it is the earlier instant.
        var offset = _zone.IsAmbiguousTime(local) ? _zone.GetAmbiguousTimeOffsets(local).Max() : _zone.GetUtcOffset(local);
        return DateTime.SpecifyKind(local - offset, DateTimeKind.Utc);
    }

    /// <summary>
    /// The instant an EDGE of a local range falls on. Unlike a slot, an edge inside the spring-forward gap still
    /// means something: "open from 02:30" on a day that jumps from 02:00 to 03:00 opens at 03:00.
    /// </summary>
    public DateTime EdgeToUtc(DateTime local)
    {
        if (ToUtc(local) is { } utc)
        {
            return utc;
        }

        var after = local.AddTicks(-(local.Ticks % TimeSpan.TicksPerMinute));
        while (_zone.IsInvalidTime(after))
        {
            after = after.AddMinutes(1);
        }

        return ToUtc(after)!.Value;
    }

    public TimeRange ToUtc(TimeRange local) => new(EdgeToUtc(local.Start), EdgeToUtc(local.End));

    public DateTime ToLocal(DateTime utc) => DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(utc, _zone), DateTimeKind.Unspecified);

    public DateOnly LocalDate(DateTime utc) => DateOnly.FromDateTime(ToLocal(utc));

    /// <summary>False only for an instant in the repeated hour's second pass, which BR-07 never offers.</summary>
    public bool IsFirstOccurrence(DateTime utc) => ToUtc(ToLocal(utc)) == utc;
}

/// <summary>
/// One instant as somebody reads it on their own wall. The offset is part of it: it is what tells the two 01:30s
/// of a fall-back night apart.
/// </summary>
/// <param name="TimeZoneId">Always shown next to the time when customer and business are in different zones.</param>
public sealed record LocalReading(DateTimeOffset At, string TimeZoneId)
{
    public static LocalReading Of(DateTime utc, string timeZoneId) =>
        new(TimeZoneInfo.ConvertTime(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)), IanaTimeZone.Find(timeZoneId)), timeZoneId);

    /// <summary>"Mon 28 Dec 2026, 18:00".</summary>
    public string Display => At.ToString("ddd d MMM yyyy, HH:mm", System.Globalization.CultureInfo.InvariantCulture);
}
