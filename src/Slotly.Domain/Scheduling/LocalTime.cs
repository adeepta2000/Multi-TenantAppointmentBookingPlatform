using System.Globalization;
using Slotly.Domain.Common;

namespace Slotly.Domain.Scheduling;

/// <summary>
/// A half-open span <c>[Start, End)</c> of LOCAL wall-clock time within one day (BR-05). It carries no date,
/// offset or zone: it is a rule ("9 to 5"), not an instant. Conversion to UTC happens once, at the edge of
/// the availability calculation (BR-06).
/// </summary>
public readonly record struct LocalTimeRange(TimeOnly Start, TimeOnly End)
{
    /// <summary>What is left of <paramref name="ranges"/> once <paramref name="cut"/> is taken out: a cut in the middle leaves two pieces.</summary>
    public static IReadOnlyList<LocalTimeRange> Subtract(IEnumerable<LocalTimeRange> ranges, LocalTimeRange cut)
    {
        var left = new List<LocalTimeRange>();
        foreach (var range in ranges)
        {
            if (cut.End <= range.Start || cut.Start >= range.End)
            {
                left.Add(range);
                continue;
            }

            if (cut.Start > range.Start)
            {
                left.Add(range with { End = cut.Start });
            }

            if (cut.End < range.End)
            {
                left.Add(range with { Start = cut.End });
            }
        }

        return left;
    }
}

/// <summary>Reads and checks the local times and dates recurring rules are made of.</summary>
public static class LocalTime
{
    public const string Format = "HH:mm";

    /// <summary>
    /// Parses <c>HH:mm</c> and nothing else. An offset or a UTC marker ("09:00Z", "09:00+06:00") is refused
    /// rather than dropped: the caller has misunderstood what these columns hold (BR-05).
    /// </summary>
    public static TimeOnly Parse(string? value, string code) =>
        TimeOnly.TryParseExact(value?.Trim(), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time
            : throw new DomainException(code, "Times are local wall-clock times written as HH:mm (for example 09:00), with no offset or time zone.");

    /// <summary>Null or blank stays null; anything else must parse.</summary>
    public static TimeOnly? ParseOptional(string? value, string code) => string.IsNullOrWhiteSpace(value) ? null : Parse(value, code);

    public static string? Text(TimeOnly? time) => time?.ToString(Format, CultureInfo.InvariantCulture);

    internal static void EnsureOrder(TimeOnly start, TimeOnly end, string code, string message)
    {
        if (end <= start)
        {
            throw new DomainException(code, message);
        }
    }

    internal static void EnsureDay(DayOfWeek day, string code)
    {
        if (!Enum.IsDefined(day))
        {
            throw new DomainException(code, "Unknown day of the week.");
        }
    }

    /// <summary>Catches typos such as the year 0026 or 9999, and keeps date arithmetic away from the type's limits.</summary>
    internal static void EnsurePlausible(DateOnly date, string code)
    {
        if (date.Year is < 2000 or > 2100)
        {
            throw new DomainException(code, "Dates are between the years 2000 and 2100.");
        }
    }
}
