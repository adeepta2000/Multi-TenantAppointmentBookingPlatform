using System.Globalization;
using Slotly.Domain.Scheduling;
using Slotly.Domain.Scheduling.Availability;

namespace Slotly.Domain.Tests.Scheduling.Availability;

/// <summary>
/// One ordinary day to vary: Wednesday 2 December 2026, one location open 09:00 to 17:00, one person working all
/// of it, a 60-minute service without buffers, an hourly grid, and a clock two days earlier with no policies in
/// the way. Every test changes only what it is about.
/// </summary>
internal static class Scenario
{
    public const string Dhaka = "Asia/Dhaka";
    public const string London = "Europe/London";
    public const string NewYork = "America/New_York";

    public const long Nadia = 1;
    public const long Farhan = 2;
    public const long Haircut = 100;
    public const long Yoga = 200;

    public static readonly DateOnly Wednesday = new(2026, 12, 2);

    public static AvailabilityInput Day(string zone = Dhaka, DateOnly? date = null, string open = "09:00", string close = "17:00")
    {
        var day = date ?? Wednesday;
        return new AvailabilityInput
        {
            From = day,
            To = day,
            TimeZoneId = zone,
            Now = new DateTimeOffset(day.AddDays(-2).ToDateTime(new TimeOnly(0, 0)), TimeSpan.Zero),
            Service = Lasting(60),
            Policy = new BookingRules { MaxHorizonDays = 60, SlotGranularityMinutes = 60 },
            Staff = [Works(Nadia, Local(day, open, close))],
            BusinessHours = [Local(day, open, close)],
        };
    }

    public static SlotService Lasting(int minutes, int before = 0, int after = 0, int capacity = 1, long service = Haircut) =>
        new(service, TimeSpan.FromMinutes(minutes), TimeSpan.FromMinutes(before), TimeSpan.FromMinutes(after), capacity);

    public static CandidateStaff Works(long staff, params TimeRange[] working) => new(staff, working);

    public static BookingRules Every(this BookingRules rules, int minutes) => rules with { SlotGranularityMinutes = minutes };

    public static AvailabilityInput Grid(this AvailabilityInput input, int minutes) => input with { Policy = input.Policy.Every(minutes) };

    public static AvailabilityInput BackToBack(this AvailabilityInput input) => input with { Policy = input.Policy with { SlotMode = SlotMode.BackToBack } };

    public static AvailabilityInput Booked(this AvailabilityInput input, params ExistingBooking[] bookings) =>
        input with { Bookings = [.. input.Bookings, .. bookings] };

    public static AvailabilityInput WithStaff(this AvailabilityInput input, Func<CandidateStaff, CandidateStaff> change) =>
        input with { Staff = input.Staff.Select(change).ToList() };

    public static TimeRange Local(DateOnly date, string start, string end) =>
        TimeRange.On(date, new LocalTimeRange(TimeOnly.Parse(start, CultureInfo.InvariantCulture), TimeOnly.Parse(end, CultureInfo.InvariantCulture)));

    /// <summary>A booking given by its local start on the input's first day, with its own buffers.</summary>
    public static ExistingBooking Booking(
        this AvailabilityInput input, string start, int minutes, int before = 0, int after = 0,
        long staff = Nadia, long service = Haircut, DateOnly? date = null, params long[] resources)
    {
        var local = (date ?? input.From).ToDateTime(TimeOnly.Parse(start, CultureInfo.InvariantCulture));
        var utc = new LocationClock(input.TimeZoneId).ToUtc(local)!.Value;
        return new ExistingBooking(staff, service, utc, utc.AddMinutes(minutes), utc.AddMinutes(-before), utc.AddMinutes(minutes + after), resources);
    }

    /// <summary>The offered start times as the location's own clock shows them.</summary>
    public static List<string> Starts(this AvailabilityInput input)
    {
        var clock = new LocationClock(input.TimeZoneId);
        return AvailabilityEngine.FindSlots(input).Select(s => clock.ToLocal(s.StartUtc).ToString("HH:mm", CultureInfo.InvariantCulture)).ToList();
    }

    public static List<DateTime> StartsUtc(this AvailabilityInput input) => AvailabilityEngine.FindSlots(input).Select(s => s.StartUtc).ToList();

    public static Slot? SlotAt(this AvailabilityInput input, string start)
    {
        var clock = new LocationClock(input.TimeZoneId);
        return AvailabilityEngine.FindSlots(input).SingleOrDefault(s => clock.ToLocal(s.StartUtc).ToString("HH:mm", CultureInfo.InvariantCulture) == start);
    }

    public static DateTime Utc(int year, int month, int day, int hour, int minute = 0) => new(year, month, day, hour, minute, 0, DateTimeKind.Utc);
}
