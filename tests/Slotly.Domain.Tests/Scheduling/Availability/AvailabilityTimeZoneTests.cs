using Slotly.Domain.Common;
using Slotly.Domain.Scheduling;
using Slotly.Domain.Scheduling.Availability;
using static Slotly.Domain.Tests.Scheduling.Availability.Scenario;

namespace Slotly.Domain.Tests.Scheduling.Availability;

/// <summary>
/// The correctness section (BR-05, BR-06, BR-07, spec §2.4), in zones with and without DST. Expected instants are
/// written out in UTC, so nothing here is checked against the conversion it is testing.
/// </summary>
public sealed class AvailabilityTimeZoneTests
{
    private static readonly DateOnly NewYorkSpring = new(2027, 3, 14); // 02:00 EST becomes 03:00 EDT
    private static readonly DateOnly NewYorkAutumn = new(2026, 11, 1); // 02:00 EDT becomes 01:00 EST
    private static readonly DateOnly LondonSpring = new(2027, 3, 28); // 01:00 GMT becomes 02:00 BST

    // ---- Spring forward: a local time that does not exist ----------------------------------------

    [Fact]
    public void Spring_forward_0230_does_not_exist_and_gives_no_slot()
    {
        var night = Day(NewYork, NewYorkSpring, "01:00", "05:00").Grid(30) with { Service = Lasting(30) };

        Assert.Equal(["01:00", "01:30", "03:00", "03:30", "04:00", "04:30"], night.Starts());
        Assert.Equal([Utc(2027, 3, 14, 6), Utc(2027, 3, 14, 6, 30), Utc(2027, 3, 14, 7), Utc(2027, 3, 14, 7, 30)], night.StartsUtc()[..4]);

        // Read with the winter offset, 02:30 would be 07:30 UTC: a second, hidden 03:30 for the same person.
        Assert.All(AvailabilityEngine.FindSlots(night), slot => Assert.Single(slot.Staff));
        Assert.Null(new LocationClock(NewYork).ToUtc(NewYorkSpring.ToDateTime(new TimeOnly(2, 30))));
    }

    [Fact]
    public void Spring_forward_an_appointment_across_the_gap_keeps_its_real_length()
    {
        // 01:30 EST plus an hour is 03:30 EDT. The night from 01:00 to 04:00 has two real hours in it, not three.
        var night = Day(NewYork, NewYorkSpring, "01:00", "04:00").Grid(30);

        Assert.Equal(["01:00", "01:30", "03:00"], night.Starts());
        Assert.Equal(TimeSpan.FromHours(1), night.SlotAt("01:30")!.Staff[0].EndUtc - night.SlotAt("01:30")!.StartUtc);
    }

    [Fact]
    public void Spring_forward_opening_inside_the_gap_opens_when_the_gap_ends()
    {
        Assert.Equal([Utc(2027, 3, 14, 7), Utc(2027, 3, 14, 8)], Day(NewYork, NewYorkSpring, "02:30", "05:00").StartsUtc());
        Assert.Empty(Day(NewYork, NewYorkSpring, "02:00", "03:00").Starts()); // open only during an hour that never happens
    }

    // ---- Fall back: a local time that occurs twice -----------------------------------------------

    [Fact]
    public void Fall_back_0130_occurs_twice_and_gives_exactly_one_slot_the_first()
    {
        var night = Day(NewYork, NewYorkAutumn, "00:00", "04:00").Grid(30) with { Service = Lasting(30) };

        Assert.Single(night.Starts(), "01:30");
        Assert.Equal(["00:00", "00:30", "01:00", "01:30", "02:00", "02:30", "03:00", "03:30"], night.Starts());
        Assert.Equal(Utc(2026, 11, 1, 5, 30), night.SlotAt("01:30")!.StartUtc); // EDT (-4); the second is 06:30 UTC
        Assert.Equal(Utc(2026, 11, 1, 7), night.SlotAt("02:00")!.StartUtc); // EST (-5)
    }

    [Fact]
    public void Fall_back_a_booking_in_the_first_pass_does_not_make_the_second_pass_bookable()
    {
        var night = Day(NewYork, NewYorkAutumn, "01:00", "02:00").Grid(30) with { Service = Lasting(30) };
        night = night.Booked(night.Booking("01:30", 30));

        Assert.Equal([Utc(2026, 11, 1, 5)], night.StartsUtc());
        Assert.Equal([Utc(2026, 11, 1, 5)], night.BackToBack().StartsUtc()); // free from 06:00 UTC, which reads 01:00 again
    }

    // ---- Local rules in local time (BR-05) -------------------------------------------------------

    [Fact]
    public void Nine_oclock_is_nine_oclock_on_both_sides_of_a_DST_change()
    {
        var dates = new[] { LondonSpring.AddDays(-1), LondonSpring, LondonSpring.AddDays(1) };
        var hours = dates.Select(d => Local(d, "09:00", "10:00")).ToArray();
        var input = Day(London, dates[0]) with { To = dates[2], BusinessHours = hours, Staff = [Works(Nadia, hours)] };

        Assert.Equal(["09:00", "09:00", "09:00"], input.Starts());
        Assert.Equal([Utc(2027, 3, 27, 9), Utc(2027, 3, 28, 8), Utc(2027, 3, 29, 8)], input.StartsUtc());
    }

    [Theory]
    [InlineData("Asia/Kathmandu", 3, 15)] // +05:45
    [InlineData("Asia/Kolkata", 3, 30)] // +05:30
    [InlineData(Dhaka, 3, 0)] // +06:00
    public void The_grid_follows_the_wall_clock_in_zones_that_are_not_whole_hours_from_UTC(string zone, int utcHour, int utcMinute)
    {
        var day = Day(zone, open: "09:00", close: "11:00");

        Assert.Equal(["09:00", "10:00"], day.Starts());
        Assert.Equal(Utc(2026, 12, 2, utcHour, utcMinute), day.StartsUtc()[0]);
    }

    [Fact]
    public void A_30_minute_DST_change_loses_and_repeats_half_an_hour()
    {
        // Lord Howe Island moves its clocks by 30 minutes: 02:00 to 02:30 on 4 October 2026, back on 4 April 2027.
        const string LordHowe = "Australia/Lord_Howe";
        var spring = Day(LordHowe, new DateOnly(2026, 10, 4), "01:30", "03:00").Grid(15) with { Service = Lasting(15) };
        var autumn = Day(LordHowe, new DateOnly(2027, 4, 4), "01:30", "02:15").Grid(15) with { Service = Lasting(15) };

        Assert.Equal(["01:30", "01:45", "02:30", "02:45"], spring.Starts());
        Assert.Equal(["01:30", "01:45", "02:00"], autumn.Starts());
        Assert.Equal(Utc(2027, 4, 3, 14, 30), autumn.StartsUtc()[0]); // +11, the first pass
    }

    // ---- Midnight --------------------------------------------------------------------------------

    [Fact]
    public void A_booking_spanning_local_midnight_takes_time_on_both_days()
    {
        var thursday = Wednesday.AddDays(1);
        TimeRange[] hours = [Local(Wednesday, "22:00", "23:59"), Local(thursday, "00:00", "02:00")];
        var night = Day() with { To = thursday, BusinessHours = hours, Staff = [Works(Nadia, hours)] };
        night = night.Grid(30) with { Service = Lasting(30) };

        // 23:30 to 00:30 in Dhaka is one stretch in UTC.
        var booked = night.Booked(night.Booking("23:30", 60));

        Assert.Equal(["22:00", "22:30", "23:00", "00:30", "01:00", "01:30"], booked.Starts());

        // Asked for one day alone, each still sees the booking that starts or ends in the other.
        Assert.Equal(["22:00", "22:30", "23:00"], (booked with { To = Wednesday }).Starts());
        Assert.Equal(["00:30", "01:00", "01:30"], (booked with { From = thursday }).Starts());
    }

    [Fact]
    public void A_slot_may_span_local_midnight_and_belongs_to_the_day_it_starts_on()
    {
        var thursday = Wednesday.AddDays(1);
        TimeRange[] hours = [new(Wednesday.ToDateTime(new TimeOnly(22, 0)), thursday.ToDateTime(TimeOnly.MinValue)), Local(thursday, "00:00", "01:00")];
        var night = Day() with { BusinessHours = hours, Staff = [Works(Nadia, hours)] };
        night = night.Grid(30) with { Service = Lasting(90) };

        Assert.Equal(["22:00", "22:30", "23:00", "23:30"], night.Starts()); // 23:30 ends at 01:00
        Assert.Empty((night with { From = thursday, To = thursday }).Starts());
    }

    // ---- The customer's clock --------------------------------------------------------------------

    [Fact]
    public void A_business_in_Dhaka_and_a_customer_in_New_York_see_the_same_slot_at_their_own_times()
    {
        var slot = Day(Dhaka).SlotAt("09:00")!;
        var (business, customer) = (LocalReading.Of(slot.StartUtc, Dhaka), LocalReading.Of(slot.StartUtc, NewYork));

        Assert.Equal(Utc(2026, 12, 2, 3), slot.StartUtc);
        Assert.Equal("Wed 2 Dec 2026, 09:00", business.Display);
        Assert.Equal("Tue 1 Dec 2026, 22:00", customer.Display); // the evening before
        Assert.Equal(business.At.UtcDateTime, customer.At.UtcDateTime);
        Assert.Equal((Dhaka, NewYork), (business.TimeZoneId, customer.TimeZoneId));
    }

    [Fact]
    public void The_same_Dhaka_time_moves_by_an_hour_for_New_York_when_New_York_changes_its_clocks()
    {
        var summer = LocalReading.Of(Day(Dhaka, NewYorkAutumn.AddDays(-1)).SlotAt("09:00")!.StartUtc, NewYork);
        var winter = LocalReading.Of(Day(Dhaka, NewYorkAutumn.AddDays(2)).SlotAt("09:00")!.StartUtc, NewYork);

        Assert.Equal((23, 22), (summer.At.Hour, winter.At.Hour));
    }

    [Theory]
    [InlineData("Eastern Standard Time")] // a Windows name
    [InlineData("+06:00")]
    [InlineData("Mars/Olympus")]
    [InlineData("")]
    public void A_customer_zone_that_is_not_IANA_is_refused(string zone)
    {
        Assert.Equal("timezone.not_iana", Assert.Throws<DomainException>(() => LocalReading.Of(Utc(2026, 12, 2, 3), zone)).Code);
    }

    [Theory]
    [InlineData("UTC")]
    [InlineData("Etc/GMT+5")]
    [InlineData("America/Argentina/Buenos_Aires")]
    public void A_customer_may_be_in_any_zone_a_browser_reports(string zone)
    {
        Assert.Equal(Utc(2026, 12, 2, 3), LocalReading.Of(Utc(2026, 12, 2, 3), zone).At.UtcDateTime);
    }

    // ---- Policy in the location's zone -----------------------------------------------------------

    [Fact]
    public void The_same_day_cutoff_is_read_on_the_locations_calendar()
    {
        // 20:00 UTC on 1 December is already 02:00 on the 2nd in Dhaka: "today" is the 2nd, and 4pm is not past.
        var day = Day(Dhaka) with { Now = new DateTimeOffset(Utc(2026, 12, 1, 20)) };
        day = day with { Policy = day.Policy with { SameDayCutoffTime = new TimeOnly(16, 0) } };

        Assert.Equal(8, day.Starts().Count);
        Assert.Empty((day with { Policy = day.Policy with { SameDayCutoffTime = new TimeOnly(1, 0) } }).Starts());
    }
}
