namespace Slotly.Domain.Scheduling.Availability;

/// <summary>
/// One recurring weekly block of local hours and the dates it is in force, both inclusive (FR-3.6). Opening
/// hours have no dates of their own: leave <paramref name="From"/> and <paramref name="To"/> out.
/// </summary>
public readonly record struct WeeklyHours(DayOfWeek Day, LocalTimeRange Hours, DateOnly From = default, DateOnly? To = null)
{
    public bool AppliesOn(DateOnly date) => Day == date.DayOfWeek && From <= date && (To is null || To >= date);

    /// <summary>
    /// Steps 3a and 3b of spec §2.3: the pattern in force ON EACH DATE, written out as local ranges. A schedule
    /// that changes halfway through the range gives the old hours before its date and the new ones after.
    /// </summary>
    public static IReadOnlyList<TimeRange> Expand(IReadOnlyCollection<WeeklyHours> pattern, DateOnly from, DateOnly to)
    {
        var ranges = new List<TimeRange>();
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            ranges.AddRange(pattern.Where(p => p.AppliesOn(date)).Select(p => TimeRange.On(date, p.Hours)));
        }

        return ranges;
    }
}
