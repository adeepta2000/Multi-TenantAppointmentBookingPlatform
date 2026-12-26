using Slotly.Domain.Common;
using Slotly.Domain.Scheduling;
using Slotly.Domain.Scheduling.Availability;
using static Slotly.Domain.Tests.Scheduling.Availability.Scenario;

namespace Slotly.Domain.Tests.Scheduling.Availability;

/// <summary>The test list of spec §2.3, except the time zone cases, which are in AvailabilityTimeZoneTests.</summary>
public sealed class AvailabilityEngineTests
{
    // ---- Fitting into the day (BR-04) ------------------------------------------------------------

    [Fact]
    public void An_empty_day_offers_every_grid_point_the_service_fits_after()
    {
        Assert.Equal(["09:00", "10:00", "11:00", "12:00", "13:00", "14:00", "15:00", "16:00"], Day().Starts());
    }

    [Fact]
    public void A_service_that_fits_the_last_gap_exactly_is_offered_and_one_minute_more_is_not()
    {
        var day = Day();
        var lastHourLeft = day.Booked(day.Booking("09:00", 7 * 60));

        Assert.Equal(["16:00"], (lastHourLeft with { Service = Lasting(60) }).Starts());
        Assert.Empty((lastHourLeft with { Service = Lasting(61) }).Starts());
    }

    [Theory]
    [InlineData(30, 1)]
    [InlineData(45, 0)]
    public void A_45_minute_service_is_never_offered_in_a_30_minute_gap(int minutes, int offered)
    {
        var day = Day(open: "09:00", close: "12:00").Grid(15);
        var gapAtTen = day.Booked(day.Booking("09:00", 60), day.Booking("10:30", 90)) with { Service = Lasting(minutes) };

        Assert.Equal(offered, gapAtTen.Starts().Count);
    }

    [Fact]
    public void The_buffers_of_the_service_have_to_fit_inside_working_hours_too()
    {
        var day = Day(open: "09:00", close: "12:00").Grid(15) with { Service = Lasting(60, before: 15, after: 30) };

        Assert.Equal(["09:15", "09:30", "09:45", "10:00", "10:15", "10:30"], day.Starts());
    }

    [Fact]
    public void Working_blocks_that_touch_are_one_stretch()
    {
        var day = Day(open: "09:00", close: "12:00") with { Staff = [Works(Nadia, Local(Wednesday, "09:00", "10:30"), Local(Wednesday, "10:30", "12:00"))] };

        Assert.Equal(["09:00", "10:00", "11:00"], day.Starts());
    }

    [Fact]
    public void The_grid_is_counted_from_midnight_and_not_from_the_start_of_the_shift()
    {
        Assert.Equal(["09:30", "10:00", "10:30", "11:00"], Day(open: "09:10", close: "12:00").Grid(30).Starts());
    }

    // ---- Bookings and buffers (BR-02) ------------------------------------------------------------

    [Fact]
    public void Back_to_back_bookings_without_buffers_leave_the_slot_between_them()
    {
        var day = Day(open: "09:00", close: "12:00");

        Assert.Equal(["10:00"], day.Booked(day.Booking("09:00", 60), day.Booking("11:00", 60)).Starts());
    }

    [Theory]
    [InlineData(15, 0)] // on the booking before the gap
    [InlineData(0, 15)] // on the booking after it
    public void The_same_with_a_15_minute_buffer_on_either_booking_removes_the_slot(int afterFirst, int beforeSecond)
    {
        var day = Day(open: "09:00", close: "12:00");

        Assert.Empty(day.Booked(day.Booking("09:00", 60, after: afterFirst), day.Booking("11:00", 60, before: beforeSecond)).Starts());
    }

    [Fact]
    public void The_same_with_a_15_minute_buffer_on_the_requested_service_removes_the_slot()
    {
        var day = Day(open: "09:00", close: "12:00") with { Service = Lasting(60, after: 15) };

        Assert.Empty(day.Booked(day.Booking("09:00", 60), day.Booking("11:00", 60)).Starts());
    }

    [Fact]
    public void A_booking_takes_its_own_buffers_and_not_those_of_the_requested_service()
    {
        // Booked when the service had no buffer; the requested service has 30 minutes before. Expanding the
        // booking by the REQUESTED buffers would lose 10:30.
        var day = Day(open: "09:00", close: "12:00").Grid(30) with { Service = Lasting(60, before: 30) };

        Assert.Equal(["10:30", "11:00"], day.Booked(day.Booking("09:00", 60)).Starts());
    }

    [Fact]
    public void A_booking_of_a_colleague_takes_nothing()
    {
        var day = Day(open: "09:00", close: "11:00");

        Assert.Equal(["09:00", "10:00"], day.Booked(day.Booking("09:00", 60, staff: Farhan)).Starts());
    }

    // ---- Breaks, time off, holidays, hours -------------------------------------------------------

    [Fact]
    public void A_lunch_break_splits_the_day()
    {
        var day = Day().WithStaff(s => s with { Breaks = [Local(Wednesday, "13:00", "14:00")] }) with { Service = Lasting(90) };

        Assert.Equal(["09:00", "10:00", "11:00", "14:00", "15:00"], day.Starts());
    }

    [Fact]
    public void Time_off_in_the_middle_of_a_shift_splits_it_in_two()
    {
        var day = Day().WithStaff(s => s with { TimeOff = [Local(Wednesday, "11:30", "14:30")] });

        Assert.Equal(["09:00", "10:00", "15:00", "16:00"], day.Starts());
    }

    [Fact]
    public void Time_off_over_several_days_takes_the_days_between_whole()
    {
        var days = Enumerable.Range(0, 4).Select(i => Wednesday.AddDays(i)).ToList();
        var hours = days.Select(d => Local(d, "09:00", "11:00")).ToArray();
        var off = new TimeRange(days[0].ToDateTime(new TimeOnly(10, 0)), days[2].ToDateTime(new TimeOnly(10, 0)));
        var input = Day() with { To = days[3], BusinessHours = hours, Staff = [Works(Nadia, hours) with { TimeOff = [off] }] };

        Assert.Equal(["09:00", "10:00", "09:00", "10:00"], input.Starts()); // Wed morning, Fri from 10, all of Sat
        Assert.Equal([days[0], days[2], days[3], days[3]], input.StartsUtc().Select(new LocationClock(Dhaka).LocalDate));
    }

    [Fact]
    public void A_holiday_closes_the_location_for_the_day_or_for_part_of_it()
    {
        Assert.Empty((Day() with { Holidays = [TimeRange.WholeDay(Wednesday)] }).Starts());
        Assert.Equal(["09:00", "10:00"], (Day() with { Holidays = [Local(Wednesday, "11:00", "17:00")] }).Starts());
    }

    [Fact]
    public void Only_the_hours_that_are_both_open_and_worked_count()
    {
        var earlyShift = Day(open: "10:00", close: "20:00") with { Staff = [Works(Nadia, Local(Wednesday, "08:00", "13:00"))] };

        Assert.Equal(["10:00", "11:00", "12:00"], earlyShift.Starts());
        Assert.Empty((earlyShift with { BusinessHours = [] }).Starts());
        Assert.Empty((earlyShift with { Staff = [Works(Nadia)] }).Starts());
    }

    [Fact]
    public void A_schedule_that_changes_inside_the_range_gives_each_date_its_own_hours()
    {
        // 9 to 11 until Thursday; 14 to 16 from Friday on.
        var friday = Wednesday.AddDays(2);
        var (mornings, afternoons) = (Hours("09:00", "11:00"), Hours("14:00", "16:00"));
        var pattern = Enum.GetValues<DayOfWeek>().SelectMany(d => new[]
        {
            new WeeklyHours(d, mornings, new DateOnly(2026, 1, 1), friday.AddDays(-1)),
            new WeeklyHours(d, afternoons, friday),
        }).ToList();
        var open = Enum.GetValues<DayOfWeek>().Select(d => new WeeklyHours(d, Hours("08:00", "20:00"))).ToList();
        var (from, to) = (Wednesday, Wednesday.AddDays(3));

        var input = Day() with { To = to, BusinessHours = WeeklyHours.Expand(open, from, to), Staff = [Works(Nadia, [.. WeeklyHours.Expand(pattern, from, to)])] };

        Assert.Equal(["09:00", "10:00", "09:00", "10:00", "14:00", "15:00", "14:00", "15:00"], input.Starts());
    }

    // ---- Several staff (FR-4.5) ------------------------------------------------------------------

    [Fact]
    public void Any_staff_gives_each_time_once_with_everybody_who_is_free()
    {
        var day = TwoStaff(Day(open: "09:00", close: "12:00"));
        var slots = AvailabilityEngine.FindSlots(day.Booked(day.Booking("09:00", 60), day.Booking("10:00", 60, staff: Farhan)));

        Assert.Equal([[Farhan], [Nadia], [Nadia, Farhan]], slots.Select(s => s.Staff.Select(f => f.StaffId).ToArray()));
    }

    [Fact]
    public void Somebody_who_takes_longer_is_offered_only_where_their_own_duration_fits()
    {
        var day = Day(open: "09:00", close: "11:00");
        day = day with { Staff = [day.Staff[0], day.Staff[0] with { StaffId = Farhan, Duration = TimeSpan.FromMinutes(90) }] };

        Assert.Equal([Nadia, Farhan], day.SlotAt("09:00")!.Staff.Select(s => s.StaffId));
        Assert.Equal(90, (day.SlotAt("09:00")!.Staff[1].EndUtc - day.SlotAt("09:00")!.StartUtc).TotalMinutes);
        Assert.Equal([Nadia], day.SlotAt("10:00")!.Staff.Select(s => s.StaffId));
    }

    // ---- Resources (BR-02, FR-3.9) ---------------------------------------------------------------

    [Fact]
    public void Two_staff_sharing_one_room_the_second_is_unavailable_although_free()
    {
        const long OnlyRoom = 7;
        var day = TwoStaff(Day(open: "09:00", close: "12:00")) with { Resources = [new RequiredResource(1, 1, [OnlyRoom])] };

        // Nadia has the room from 10 to 11, and keeps it 15 minutes more to clean it.
        var booked = day.Booked(day.Booking("10:00", 60, after: 15, resources: OnlyRoom));

        Assert.Equal([Nadia, Farhan], booked.SlotAt("09:00")!.Staff.Select(s => s.StaffId));
        Assert.Null(booked.SlotAt("10:00")); // Farhan is free, the room is not
        Assert.Null(booked.SlotAt("11:00")); // the room's buffer counts as well
        Assert.Equal([Farhan], (booked with { Resources = [] }).SlotAt("10:00")!.Staff.Select(s => s.StaffId));
    }

    [Fact]
    public void A_second_room_makes_the_second_person_available_again()
    {
        var day = TwoStaff(Day(open: "09:00", close: "12:00")) with { Resources = [new RequiredResource(1, 1, [7, 8])] };

        Assert.Equal([Farhan], day.Booked(day.Booking("10:00", 60, resources: 7)).SlotAt("10:00")!.Staff.Select(s => s.StaffId));
        Assert.Null(day.Booked(day.Booking("10:00", 60, resources: 7), day.Booking("10:00", 60, staff: 3, resources: 8)).SlotAt("10:00"));
    }

    [Fact]
    public void One_room_has_to_be_free_from_start_to_end()
    {
        // At every moment one of the two rooms is free, but neither is free for the whole of 10:00 to 11:00.
        var day = Day(open: "10:00", close: "11:00") with { Resources = [new RequiredResource(1, 1, [7, 8])] };
        day = day.Booked(day.Booking("10:00", 30, staff: 3, resources: 7), day.Booking("10:30", 30, staff: 4, resources: 8));

        Assert.Empty(day.Starts());
        Assert.Equal(["10:00", "10:30"], (day.Grid(30) with { Service = Lasting(30) }).Starts());
    }

    [Fact]
    public void Every_required_type_and_the_whole_quantity_must_be_available()
    {
        var day = Day(open: "09:00", close: "11:00");
        var twoChairs = new RequiredResource(1, 2, [7, 8, 9]);
        var laser = new RequiredResource(2, 1, [20]);
        var chairsTaken = day.Booked(day.Booking("09:00", 60, staff: 3, resources: [7, 8]));

        Assert.Equal(["10:00"], (chairsTaken with { Resources = [twoChairs] }).Starts());
        Assert.Equal(["09:00", "10:00"], (chairsTaken with { Resources = [laser] }).Starts());
        Assert.Empty((chairsTaken.Booked(day.Booking("10:00", 60, staff: 4, resources: 20)) with { Resources = [twoChairs, laser] }).Starts());
        Assert.Empty((day with { Resources = [new RequiredResource(1, 2, [7])] }).Starts()); // the location only has one
    }

    // ---- Group classes (FR-4.6, BR-11) -----------------------------------------------------------

    [Theory]
    [InlineData(0, 8)]
    [InlineData(7, 1)]
    [InlineData(8, null)]
    public void A_class_of_8_is_offered_until_it_is_full(int booked, int? remaining)
    {
        var day = YogaMorning();
        day = day.Booked([.. Enumerable.Range(0, booked).Select(_ => day.Booking("10:00", 60, service: Yoga, resources: 7))]);

        Assert.Equal(remaining, day.SlotAt("10:00")?.Staff.Single().RemainingCapacity);
        Assert.Equal(8, day.SlotAt("09:00")!.Staff.Single().RemainingCapacity); // per start time, not per day
    }

    [Fact]
    public void A_class_can_be_joined_at_its_own_start_and_blocks_every_other_overlapping_start()
    {
        var day = YogaMorning().Grid(30);
        day = day.Booked(day.Booking("10:00", 60, service: Yoga, resources: 7));

        Assert.Equal(["09:00", "10:00", "11:00"], day.Starts());
    }

    [Fact]
    public void A_booking_for_something_else_at_the_same_time_is_not_a_class_to_join()
    {
        var day = YogaMorning();

        Assert.Null(day.Booked(day.Booking("10:00", 60, service: Haircut)).SlotAt("10:00"));
    }

    [Fact]
    public void A_class_nobody_can_teach_any_more_is_not_offered()
    {
        var day = YogaMorning();
        day = day.Booked(day.Booking("10:00", 60, service: Yoga, resources: 7)).WithStaff(s => s with { TimeOff = [Local(Wednesday, "10:00", "11:00")] });

        Assert.Equal(["09:00", "11:00"], day.Starts());
    }

    // ---- Policy (FR-4.4, BR-08) ------------------------------------------------------------------

    [Fact]
    public void The_minimum_lead_time_removes_todays_next_two_slots()
    {
        // 09:00 in Dhaka is 03:00 UTC. Two hours' notice removes 09:00 and 10:00; 11:00 is exactly two hours away.
        var day = Day() with { Now = new DateTimeOffset(Utc(2026, 12, 2, 3)) };
        var withLead = day with { Policy = day.Policy with { MinLeadTimeMinutes = 120 } };

        Assert.Equal(day.Starts()[2..], withLead.Starts());
        Assert.Equal("11:00", withLead.Starts()[0]);
        Assert.Equal("12:00", (withLead with { Now = withLead.Now.AddSeconds(1) }).Starts()[0]);
    }

    [Fact]
    public void Staff_may_book_inside_the_lead_time_and_after_the_cutoff_but_not_in_the_past()
    {
        var day = Day() with { Now = new DateTimeOffset(Utc(2026, 12, 2, 6, 30)) }; // 12:30
        var strict = day with { Policy = day.Policy with { MinLeadTimeMinutes = 600, SameDayCutoffTime = new TimeOnly(12, 0) } };

        Assert.Empty(strict.Starts());
        Assert.Equal(["13:00", "14:00", "15:00", "16:00"], (strict with { Channel = BookingChannel.Dashboard }).Starts());
    }

    [Fact]
    public void The_booking_horizon_includes_its_last_instant_and_nothing_after()
    {
        // Ten days before 10:00 local (04:00 UTC) on the day: 10:00 is exactly on the horizon.
        var day = Day() with { Now = new DateTimeOffset(Utc(2026, 11, 22, 4)) };
        day = day with { Policy = day.Policy with { MaxHorizonDays = 10 } };

        Assert.Equal(["09:00", "10:00"], day.Starts());
        Assert.Equal(["09:00"], (day with { Now = day.Now.AddSeconds(-1) }).Starts());
        Assert.Equal(["09:00"], (day with { Now = day.Now.AddSeconds(-1), Channel = BookingChannel.Dashboard }).Starts());
    }

    [Theory]
    [InlineData(5, 59, 4)] // 11:59: still open, 13:00 to 16:00 and 12:00 itself
    [InlineData(6, 0, 0)] // 12:00: closed
    public void The_same_day_cutoff_closes_today_and_only_today(int utcHour, int utcMinute, int laterToday)
    {
        var tomorrow = Wednesday.AddDays(1);
        TimeRange[] hours = [Local(Wednesday, "13:00", "17:00"), Local(tomorrow, "09:00", "10:00")];
        var input = Day() with { Now = new DateTimeOffset(Utc(2026, 12, 2, utcHour, utcMinute)), To = tomorrow, BusinessHours = hours, Staff = [Works(Nadia, hours)] };
        input = input with { Policy = input.Policy with { SameDayCutoffTime = new TimeOnly(12, 0) } };

        Assert.Equal(laterToday + 1, input.Starts().Count);
        Assert.Equal("09:00", input.Starts()[^1]);
    }

    // ---- Multi-service (FR-4.8) ------------------------------------------------------------------

    [Fact]
    public void Several_services_need_one_contiguous_block_for_all_of_them()
    {
        // Haircut 45 + beard 30 = 75 minutes. The hour before lunch is long enough for either, not for both.
        var day = Day(open: "11:00", close: "15:30").Grid(15).WithStaff(s => s with { Breaks = [Local(Wednesday, "12:00", "14:00")] });
        var both = SlotService.Combine([Lasting(45), Lasting(30, service: 101)]);

        Assert.Equal(75, both.Duration.TotalMinutes);
        Assert.Contains("11:00", (day with { Service = Lasting(45) }).Starts());
        Assert.Equal(["14:00", "14:15"], (day with { Service = both }).Starts());
    }

    [Fact]
    public void Buffers_between_two_services_are_part_of_the_block()
    {
        var both = SlotService.Combine([Lasting(45, before: 5, after: 10), Lasting(30, before: 15, after: 20)]);

        Assert.Equal((5, 100, 20), (both.BufferBefore.TotalMinutes, both.Duration.TotalMinutes, both.BufferAfter.TotalMinutes));
    }

    [Fact]
    public void A_group_class_cannot_be_combined_with_another_service()
    {
        Assert.Equal("availability.group_combined", Assert.Throws<DomainException>(() => SlotService.Combine([Lasting(45), Lasting(60, capacity: 8)])).Code);
    }

    // ---- Back-to-back mode (FR-4.3) --------------------------------------------------------------

    [Fact]
    public void Back_to_back_starts_where_free_time_starts()
    {
        var day = Day(open: "09:10", close: "17:00").BackToBack().WithStaff(s => s with { Breaks = [Local(Wednesday, "13:00", "13:40")] });

        Assert.Equal(["09:10", "13:40"], day.Starts());
        Assert.Equal(["09:55", "13:40"], day.Booked(day.Booking("09:10", 45)).Starts());
        Assert.Equal(["10:05", "13:40"], day.Booked(day.Booking("09:10", 45, after: 10)).Starts()); // after its buffer
    }

    [Fact]
    public void Back_to_back_leaves_room_for_the_services_own_buffer_before()
    {
        var day = Day(open: "09:00", close: "12:00").BackToBack() with { Service = Lasting(60, before: 15) };

        Assert.Equal(["09:15"], day.Starts());
    }

    // ---- The function itself ---------------------------------------------------------------------

    [Fact]
    public void The_same_input_gives_the_same_slots_and_an_empty_range_gives_none()
    {
        var day = Day().Booked(Day().Booking("11:00", 60));

        Assert.Equal(day.StartsUtc(), day.StartsUtc());
        Assert.Empty((day with { To = Wednesday.AddDays(-1) }).Starts());
        Assert.Empty((day with { Staff = [] }).Starts());
    }

    [Fact]
    public void Only_dates_in_the_range_are_offered_although_neighbouring_days_are_supplied()
    {
        var hours = Enumerable.Range(-1, 3).Select(i => Local(Wednesday.AddDays(i), "09:00", "10:00")).ToArray();

        Assert.Equal([Utc(2026, 12, 2, 3)], (Day() with { BusinessHours = hours, Staff = [Works(Nadia, hours)] }).StartsUtc());
    }

    [Fact]
    public void Local_and_UTC_times_cannot_be_mixed_up()
    {
        var day = Day();
        var utcHours = new TimeRange(Utc(2026, 12, 2, 9), Utc(2026, 12, 2, 17));
        var localBooking = day.Booking("10:00", 60) with { OccupiedStartUtc = Wednesday.ToDateTime(new TimeOnly(10, 0)) };

        Assert.Throws<ArgumentException>(() => AvailabilityEngine.FindSlots(day with { BusinessHours = [utcHours] }));
        Assert.Throws<ArgumentException>(() => AvailabilityEngine.FindSlots(day.Booked(localBooking)));
    }

    private static LocalTimeRange Hours(string start, string end) => new(LocalTime.Parse(start, "test"), LocalTime.Parse(end, "test"));

    private static AvailabilityInput TwoStaff(AvailabilityInput day) => day with { Staff = [day.Staff[0], day.Staff[0] with { StaffId = Farhan }] };

    private static AvailabilityInput YogaMorning() =>
        Day(open: "09:00", close: "12:00") with { Service = Lasting(60, capacity: 8, service: Yoga), Resources = [new RequiredResource(1, 1, [7])] };
}
