namespace Slotly.Domain.Scheduling.Availability;

/// <summary>
/// A half-open span <c>[Start, End)</c>, either LOCAL wall-clock (<see cref="DateTimeKind.Unspecified"/>) or
/// UTC (<see cref="DateTimeKind.Utc"/>). The kind says which, and the engine refuses the wrong one, because
/// the two never mix: local above the conversion line, UTC below it (BR-06, spec §2.4).
/// </summary>
public readonly record struct TimeRange(DateTime Start, DateTime End)
{
    public bool IsEmpty => End <= Start;

    /// <summary>Strict on both sides, so back-to-back ranges do not overlap (spec §2.5).</summary>
    public bool Overlaps(TimeRange other) => Start < other.End && other.Start < End;

    /// <summary>These local hours on this date.</summary>
    public static TimeRange On(DateOnly date, LocalTimeRange hours) => new(date.ToDateTime(hours.Start), date.ToDateTime(hours.End));

    /// <summary>The whole local calendar day, midnight to midnight.</summary>
    public static TimeRange WholeDay(DateOnly date) => new(date.ToDateTime(TimeOnly.MinValue), date.AddDays(1).ToDateTime(TimeOnly.MinValue));
}

/// <summary>Set arithmetic on time ranges. Every result is ordered, without overlaps, and joined where ranges touch.</summary>
internal static class TimeRanges
{
    public static List<TimeRange> Union(IEnumerable<TimeRange> ranges)
    {
        var joined = new List<TimeRange>();
        foreach (var range in ranges.Where(r => !r.IsEmpty).OrderBy(r => r.Start))
        {
            if (joined.Count > 0 && range.Start <= joined[^1].End)
            {
                if (range.End > joined[^1].End)
                {
                    joined[^1] = joined[^1] with { End = range.End };
                }
            }
            else
            {
                joined.Add(range);
            }
        }

        return joined;
    }

    public static List<TimeRange> Intersect(IEnumerable<TimeRange> first, IEnumerable<TimeRange> second)
    {
        var (a, b, common) = (Union(first), Union(second), new List<TimeRange>());
        for (int i = 0, j = 0; i < a.Count && j < b.Count;)
        {
            var shared = new TimeRange(a[i].Start > b[j].Start ? a[i].Start : b[j].Start, a[i].End < b[j].End ? a[i].End : b[j].End);
            if (!shared.IsEmpty)
            {
                common.Add(shared);
            }

            if (a[i].End < b[j].End)
            {
                i++;
            }
            else
            {
                j++;
            }
        }

        return common;
    }

    /// <summary>What is left of <paramref name="ranges"/>: a cut in the middle of one leaves two.</summary>
    public static List<TimeRange> Subtract(IEnumerable<TimeRange> ranges, IEnumerable<TimeRange> cuts)
    {
        var (from, taken, left) = (Union(ranges), Union(cuts), new List<TimeRange>());
        var next = 0;
        foreach (var range in from)
        {
            while (next < taken.Count && taken[next].End <= range.Start)
            {
                next++;
            }

            var start = range.Start;
            for (var i = next; i < taken.Count && taken[i].Start < range.End; i++)
            {
                if (taken[i].Start > start)
                {
                    left.Add(new TimeRange(start, taken[i].Start));
                }

                start = taken[i].End;
            }

            if (start < range.End)
            {
                left.Add(range with { Start = start });
            }
        }

        return left;
    }

    /// <summary>True when one range of an ordered, joined set holds all of <paramref name="wanted"/> (BR-04).</summary>
    public static bool Hold(List<TimeRange> ranges, TimeRange wanted)
    {
        var (low, high) = (0, ranges.Count - 1);
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (ranges[middle].End <= wanted.Start)
            {
                low = middle + 1;
            }
            else if (ranges[middle].Start > wanted.Start)
            {
                high = middle - 1;
            }
            else
            {
                return ranges[middle].End >= wanted.End;
            }
        }

        return false;
    }
}
