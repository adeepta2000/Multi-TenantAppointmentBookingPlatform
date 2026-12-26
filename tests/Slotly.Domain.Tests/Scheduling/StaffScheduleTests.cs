using Slotly.Domain.Common;
using Slotly.Domain.Scheduling;

namespace Slotly.Domain.Tests.Scheduling;

/// <summary>
/// FR-3.6, effective dating: a schedule change applies from its date on and never rewrites history. These
/// run against the pure domain object; the same guarantee over the API and SQL Server is in
/// Slotly.IntegrationTests/Scheduling/StaffSchedulingTests.
/// </summary>
public sealed class StaffScheduleTests
{
    private const long Gulshan = 1;
    private const long Banani = 2;

    // Tuesdays, either side of a change on Tuesday 1 December 2026.
    private static readonly DateOnly Hired = new(2026, 9, 1);
    private static readonly DateOnly LastMonth = new(2026, 11, 10);
    private static readonly DateOnly DayBefore = new(2026, 11, 30); // a Monday
    private static readonly DateOnly ChangeDate = new(2026, 12, 1);
    private static readonly DateOnly NextMonth = new(2027, 1, 5);

    private static readonly LocalTimeRange NineToFive = Range("09:00", "17:00");
    private static readonly LocalTimeRange NoonToEight = Range("12:00", "20:00");

    [Fact]
    public void A_schedule_change_does_not_alter_how_a_past_date_resolves()
    {
        var staff = WorkingNineToFive();
        var before = PastDays().Select(d => (d, staff.WorkingHoursOn(d, Gulshan).ToList())).ToList();

        staff.ChangeWeeklySchedule(Gulshan, Week(NoonToEight), ChangeDate, null, today: ChangeDate);

        // Every single day from hiring to the day before the change resolves exactly as it did.
        foreach (var (day, hours) in before)
        {
            Assert.Equal(hours, staff.WorkingHoursOn(day, Gulshan));
        }

        Assert.Equal([NineToFive], staff.WorkingHoursOn(LastMonth, Gulshan));
        Assert.Equal([NineToFive], staff.WorkingHoursOn(DayBefore, Gulshan));
        Assert.Equal([NoonToEight], staff.WorkingHoursOn(ChangeDate, Gulshan));
        Assert.Equal([NoonToEight], staff.WorkingHoursOn(NextMonth, Gulshan));
    }

    [Fact]
    public void A_change_dated_in_the_future_leaves_the_days_until_then_alone()
    {
        var staff = WorkingNineToFive();

        staff.ChangeWeeklySchedule(Gulshan, Week(NoonToEight), ChangeDate, null, today: LastMonth);

        Assert.Equal([NineToFive], staff.WorkingHoursOn(LastMonth, Gulshan));
        Assert.Equal([NineToFive], staff.WorkingHoursOn(DayBefore, Gulshan));
        Assert.Equal([NoonToEight], staff.WorkingHoursOn(ChangeDate, Gulshan));
    }

    [Fact]
    public void A_change_cannot_be_dated_in_the_past()
    {
        var staff = WorkingNineToFive();

        var ex = Assert.Throws<DomainException>(() =>
            staff.ChangeWeeklySchedule(Gulshan, Week(NoonToEight), ChangeDate.AddDays(-1), null, today: ChangeDate));

        Assert.Equal("schedule.effective_from_past", ex.Code);
        Assert.Equal([NineToFive], staff.WorkingHoursOn(NextMonth, Gulshan)); // and nothing was half-applied
    }

    [Fact]
    public void Two_changes_in_a_row_keep_all_three_periods_apart()
    {
        var staff = WorkingNineToFive();
        var second = new DateOnly(2027, 1, 1);
        var evenings = Range("16:00", "22:00");

        staff.ChangeWeeklySchedule(Gulshan, Week(NoonToEight), ChangeDate, null, today: ChangeDate);
        staff.ChangeWeeklySchedule(Gulshan, Week(evenings), second, null, today: second);

        Assert.Equal([NineToFive], staff.WorkingHoursOn(LastMonth, Gulshan));
        Assert.Equal([NoonToEight], staff.WorkingHoursOn(new DateOnly(2026, 12, 31), Gulshan));
        Assert.Equal([evenings], staff.WorkingHoursOn(NextMonth, Gulshan));
    }

    [Fact]
    public void A_temporary_schedule_gives_way_to_the_one_it_interrupted()
    {
        var staff = WorkingNineToFive();
        var lastDay = new DateOnly(2026, 12, 31);

        staff.ChangeWeeklySchedule(Gulshan, Week(NoonToEight), ChangeDate, lastDay, today: LastMonth);

        Assert.Equal([NineToFive], staff.WorkingHoursOn(DayBefore, Gulshan));
        Assert.Equal([NoonToEight], staff.WorkingHoursOn(ChangeDate, Gulshan));
        Assert.Equal([NoonToEight], staff.WorkingHoursOn(lastDay, Gulshan));
        Assert.Equal(lastDay.AddDays(1), staff.Schedules.Max(b => b.EffectiveFrom)); // resumes the very next day (a Friday, off)
        Assert.Equal([NineToFive], staff.WorkingHoursOn(lastDay.AddDays(2), Gulshan));
        Assert.Equal([NineToFive], staff.WorkingHoursOn(NextMonth, Gulshan));
    }

    [Fact]
    public void Changing_a_plan_that_has_not_started_replaces_it()
    {
        var staff = WorkingNineToFive();
        staff.ChangeWeeklySchedule(Gulshan, Week(NoonToEight), ChangeDate, null, today: LastMonth);

        staff.ChangeWeeklySchedule(Gulshan, [new WeeklyBlock(DayOfWeek.Tuesday, new(8, 0), new(12, 0))], ChangeDate, null, today: LastMonth);

        Assert.Equal([Range("08:00", "12:00")], staff.WorkingHoursOn(ChangeDate, Gulshan));
        Assert.Empty(staff.WorkingHoursOn(ChangeDate.AddDays(1), Gulshan));
        Assert.Equal([NineToFive], staff.WorkingHoursOn(LastMonth, Gulshan));
    }

    [Fact]
    public void Stopping_work_at_a_location_keeps_its_history()
    {
        var staff = WorkingNineToFive();

        staff.ChangeWeeklySchedule(Gulshan, [], ChangeDate, null, today: ChangeDate);

        Assert.Empty(staff.WorkingHoursOn(NextMonth, Gulshan));
        Assert.Equal([NineToFive], staff.WorkingHoursOn(LastMonth, Gulshan));
    }

    [Fact]
    public void A_change_at_one_location_does_not_touch_another()
    {
        var staff = WorkingNineToFive();
        staff.AddWeeklySchedule(Banani, DayOfWeek.Saturday, new(10, 0), new(14, 0), Hired);

        staff.ChangeWeeklySchedule(Gulshan, Week(NoonToEight), ChangeDate, null, today: ChangeDate);

        Assert.Equal([Range("10:00", "14:00")], staff.WorkingHoursOn(new DateOnly(2026, 12, 5), Banani));
        Assert.Empty(staff.WorkingHoursOn(ChangeDate, Banani));
    }

    [Fact]
    public void A_split_shift_resolves_in_order_and_overlapping_blocks_are_refused()
    {
        var staff = WorkingNineToFive();
        staff.ChangeWeeklySchedule(
            Gulshan,
            [new WeeklyBlock(DayOfWeek.Tuesday, new(15, 0), new(20, 0)), new WeeklyBlock(DayOfWeek.Tuesday, new(9, 0), new(13, 0))],
            ChangeDate, null, today: ChangeDate);

        Assert.Equal([Range("09:00", "13:00"), Range("15:00", "20:00")], staff.WorkingHoursOn(ChangeDate, Gulshan));

        var ex = Assert.Throws<DomainException>(() => staff.ChangeWeeklySchedule(
            Gulshan,
            [new WeeklyBlock(DayOfWeek.Tuesday, new(9, 0), new(13, 0)), new WeeklyBlock(DayOfWeek.Tuesday, new(12, 0), new(20, 0))],
            ChangeDate, null, today: ChangeDate));
        Assert.Equal("schedule.overlap", ex.Code);
    }

    [Theory]
    [InlineData("09:00", "17:00", true)] // the whole day, edges included
    [InlineData("12:30", "13:30", true)] // across two blocks that touch
    [InlineData("16:30", "17:15", false)] // runs over the end
    [InlineData("08:45", "09:30", false)] // starts early
    [InlineData("18:00", "18:30", false)] // the gap of a split shift
    [InlineData("17:00", "19:00", false)] // from the end of one stretch into the next
    public void An_interval_fits_only_when_all_of_it_is_worked(string start, string end, bool expected)
    {
        var staff = StaffMember.Create(new StaffDetails("Nadia"), DateTimeOffset.UnixEpoch);
        staff.ChangeWeeklySchedule(
            Gulshan,
            [new(DayOfWeek.Tuesday, new(19, 0), new(21, 0)), new(DayOfWeek.Tuesday, new(13, 0), new(17, 0)), new(DayOfWeek.Tuesday, new(9, 0), new(13, 0))],
            ChangeDate, null, today: ChangeDate);

        Assert.Equal(expected, staff.WorksThroughout(Gulshan, At(ChangeDate, start), At(ChangeDate, end)));
        Assert.False(staff.WorksThroughout(Banani, At(ChangeDate, start), At(ChangeDate, end)));
        Assert.False(staff.WorksThroughout(Gulshan, At(ChangeDate, start), At(ChangeDate.AddDays(1), end))); // past midnight
        Assert.False(staff.WorksThroughout(Gulshan, At(ChangeDate.AddDays(-7), start), At(ChangeDate.AddDays(-7), end))); // before the pattern
    }

    private static DateTime At(DateOnly date, string time) => date.ToDateTime(LocalTime.Parse(time, "t"));

    private static StaffMember WorkingNineToFive()
    {
        var staff = StaffMember.Create(new StaffDetails("Nadia"), DateTimeOffset.UnixEpoch);
        foreach (var block in Week(NineToFive))
        {
            staff.AddWeeklySchedule(Gulshan, block.Day, block.Start, block.End, Hired);
        }

        return staff;
    }

    private static IEnumerable<DateOnly> PastDays() =>
        Enumerable.Range(0, ChangeDate.DayNumber - Hired.DayNumber).Select(Hired.AddDays);

    private static List<WeeklyBlock> Week(LocalTimeRange hours) =>
        Enum.GetValues<DayOfWeek>().Where(d => d != DayOfWeek.Friday).Select(d => new WeeklyBlock(d, hours.Start, hours.End)).ToList();

    private static LocalTimeRange Range(string start, string end) => new(LocalTime.Parse(start, "t"), LocalTime.Parse(end, "t"));
}
