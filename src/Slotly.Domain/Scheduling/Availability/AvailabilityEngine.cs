namespace Slotly.Domain.Scheduling.Availability;

/// <summary>
/// The availability engine (FR-4, spec §2.3). A pure function: the same input always gives the same slots, and it
/// reads no database, clock or setting. Step letters in the comments are those of the algorithm in the spec.
/// </summary>
public static class AvailabilityEngine
{
    /// <summary>The slots that may be offered, earliest first.</summary>
    public static IReadOnlyList<Slot> FindSlots(AvailabilityInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var window = BookingWindow.At(input.Now, input.Policy, new LocationClock(input.TimeZoneId), input.Channel);
        return Merge(FindFreeTime(input), window);
    }

    /// <summary>
    /// Steps a to k: every start time each person could take, BEFORE the time policies. Independent of
    /// <see cref="AvailabilityInput.Now"/> and <see cref="AvailabilityInput.Channel"/>, so it can be cached.
    /// </summary>
    public static IReadOnlyList<StaffSlot> FindFreeTime(AvailabilityInput input) => FindFreeTime(input, at: null);

    /// <summary>
    /// Who could start at exactly this instant, on the slot grid or not. For staff, who may put an appointment at
    /// 10:05 but still not where it does not fit (BR-04). BEFORE the time policies, like <see cref="FindFreeTime(AvailabilityInput)"/>.
    /// </summary>
    public static IReadOnlyList<StaffSlot> FindFreeAt(AvailabilityInput input, DateTime startUtc) => FindFreeTime(input, startUtc);

    private static List<StaffSlot> FindFreeTime(AvailabilityInput input, DateTime? at)
    {
        ArgumentNullException.ThrowIfNull(input);
        Validate(input);

        var clock = new LocationClock(input.TimeZoneId);
        var open = TimeRanges.Subtract(input.BusinessHours, input.Holidays);
        var resourceBusy = ResourceBusy(input.Resources, input.Bookings);
        return input.Staff.SelectMany(staff => FreeTimeOf(staff, input, clock, open, resourceBusy, at)).ToList();
    }

    /// <summary>Steps l and 4: applies the time policies, then puts everybody free at the same instant into one slot.</summary>
    public static IReadOnlyList<Slot> Merge(IEnumerable<StaffSlot> freeTime, BookingWindow window)
    {
        ArgumentNullException.ThrowIfNull(freeTime);
        ArgumentNullException.ThrowIfNull(window);
        return freeTime
            .Where(s => window.Allows(s.StartUtc))
            .GroupBy(s => s.StartUtc)
            .OrderBy(g => g.Key)
            .Select(g => new Slot(g.Key, g.ToList()))
            .ToList();
    }

    private static IEnumerable<StaffSlot> FreeTimeOf(
        CandidateStaff staff, AvailabilityInput input, LocationClock clock, List<TimeRange> open, List<TimeRange> resourceBusy, DateTime? at)
    {
        var service = staff.Duration is { } own ? input.Service with { Duration = own } : input.Service;

        // a-d: LOCAL wall-clock time.
        var working = TimeRanges.Subtract(
            TimeRanges.Intersect(open, staff.Working),
            (staff.Breaks ?? []).Concat(staff.TimeOff ?? []));

        // e: the boundary. Everything below this line is UTC.
        var workingUtc = TimeRanges.Union(working.Select(clock.ToUtc));

        // f-i: other bookings take out their own persisted buffers, not this service's.
        var bookings = input.Bookings.Where(b => b.StaffId == staff.StaffId).ToList();
        var free = TimeRanges.Subtract(workingUtc, bookings.Select(b => b.Occupied).Concat(resourceBusy));

        // j-k: candidates, and whether the WHOLE occupied interval fits (BR-04).
        var starts = at is { } exact ? [exact]
            : input.Policy.SlotMode == SlotMode.BackToBack ? BackToBackStarts(free, bookings, service, clock)
            : GridStarts(working, input.Policy.SlotGranularityMinutes, clock);
        var slots = starts
            .Where(start => Fits(start, service, free, input.Resources, input.Bookings))
            .Select(start => new StaffSlot(staff.StaffId, start, start + service.Duration, service.Capacity));

        if (service.Capacity > 1)
        {
            slots = slots.Concat(OpenClasses(staff.StaffId, service, input, workingUtc, bookings).Where(s => at is null || s.StartUtc == at));
        }

        return slots.Where(s => clock.LocalDate(s.StartUtc) is var date && date >= input.From && date <= input.To).OrderBy(s => s.StartUtc);
    }

    /// <summary>
    /// Every point of the grid inside working hours. The grid is counted from local midnight, so slots fall on
    /// :00/:15/:30 of the wall clock whatever the zone's offset (Kathmandu is +05:45). Each point is converted on
    /// its own: one that does not exist gives nothing, one that occurs twice gives its first occurrence (BR-07).
    /// </summary>
    private static IEnumerable<DateTime> GridStarts(List<TimeRange> workingLocal, int granularityMinutes, LocationClock clock)
    {
        var step = TimeSpan.FromMinutes(granularityMinutes);
        foreach (var range in workingLocal)
        {
            var sinceMidnight = range.Start.TimeOfDay.Ticks;
            var first = range.Start.Date.AddTicks((sinceMidnight + step.Ticks - 1) / step.Ticks * step.Ticks);
            for (var local = first; local < range.End; local += step)
            {
                if (clock.ToUtc(local) is { } utc)
                {
                    yield return utc;
                }
            }
        }
    }

    /// <summary>
    /// Free interval starts and booking ends. The service's own buffer before has to fit in the free interval too,
    /// so its appointment starts that much after the interval does; without the shift a service with a buffer
    /// before could never be booked in this mode.
    /// </summary>
    private static IEnumerable<DateTime> BackToBackStarts(List<TimeRange> free, List<ExistingBooking> bookings, SlotService service, LocationClock clock) =>
        free.Select(f => f.Start + service.BufferBefore)
            .Concat(bookings.Select(b => b.EndUtc))
            .Distinct()
            .Where(clock.IsFirstOccurrence);

    /// <summary>
    /// Step 4 for group services: a class already on the calendar can be joined while it has places, although its
    /// own bookings fill that time and hold its room. Everything else still has to leave the time free. Capacity
    /// counts per start time (BR-11).
    /// </summary>
    private static IEnumerable<StaffSlot> OpenClasses(
        long staffId, SlotService service, AvailabilityInput input, List<TimeRange> workingUtc, List<ExistingBooking> bookings)
    {
        foreach (var session in bookings.Where(b => b.ServiceId == service.ServiceId).GroupBy(b => b.StartUtc))
        {
            var remaining = service.Capacity - session.Count();
            if (remaining <= 0)
            {
                continue;
            }

            var others = input.Bookings.Where(b => !(b.StaffId == staffId && b.ServiceId == service.ServiceId && b.StartUtc == session.Key)).ToList();
            var free = TimeRanges.Subtract(
                workingUtc,
                others.Where(b => b.StaffId == staffId).Select(b => b.Occupied).Concat(ResourceBusy(input.Resources, others)));

            if (Fits(session.Key, service, free, input.Resources, others))
            {
                yield return new StaffSlot(staffId, session.Key, session.Key + service.Duration, remaining);
            }
        }
    }

    private static bool Fits(
        DateTime start, SlotService service, List<TimeRange> free, IReadOnlyList<RequiredResource> resources, IReadOnlyList<ExistingBooking> bookings)
    {
        var occupied = new TimeRange(start - service.BufferBefore, start + service.Duration + service.BufferAfter);
        return TimeRanges.Hold(free, occupied) && resources.All(r => HasInstanceThroughout(r, occupied, bookings));
    }

    /// <summary>
    /// A booking keeps the same room from start to end (BR-02). With several rooms, one being free at every moment
    /// is not enough: Room 1 free until 11 and Room 2 free from 11 do not make a room for 10:30 to 11:30.
    /// </summary>
    private static bool HasInstanceThroughout(RequiredResource required, TimeRange occupied, IReadOnlyList<ExistingBooking> bookings) =>
        required.InstanceIds.Count(id => !bookings.Any(b => b.Holds(id) && b.Occupied.Overlaps(occupied))) >= required.Quantity;

    /// <summary>
    /// Step h: when too few instances of some required type are left, counting bookings of ANY staff. A type with
    /// fewer instances than one booking needs is busy for good.
    /// </summary>
    private static List<TimeRange> ResourceBusy(IReadOnlyList<RequiredResource> resources, IReadOnlyList<ExistingBooking> bookings)
    {
        var busy = new List<TimeRange>();
        foreach (var required in resources)
        {
            var spare = required.InstanceIds.Count - required.Quantity;
            if (spare < 0)
            {
                return [new TimeRange(DateTime.MinValue, DateTime.MaxValue)];
            }

            // Sweep over the moments an instance is taken (+1) or released (-1). At the same moment releases
            // sort first, so back-to-back bookings do not count twice.
            var changes = required.InstanceIds
                .SelectMany(id => TimeRanges.Union(bookings.Where(b => b.Holds(id)).Select(b => b.Occupied)))
                .SelectMany(r => new[] { (At: r.Start, Change: 1), (At: r.End, Change: -1) })
                .OrderBy(c => c.At).ThenBy(c => c.Change);

            var taken = 0;
            DateTime? since = null;
            foreach (var (at, change) in changes)
            {
                taken += change;
                if (taken > spare)
                {
                    since ??= at;
                }
                else if (since is { } start)
                {
                    busy.Add(new TimeRange(start, at));
                    since = null;
                }
            }
        }

        return TimeRanges.Union(busy);
    }

    /// <summary>
    /// A UTC time given as local, or the other way round, would shift every slot by the zone's offset and still
    /// look plausible. So the kinds are checked rather than trusted.
    /// </summary>
    private static void Validate(AvailabilityInput input)
    {
        if (input.Service.Duration <= TimeSpan.Zero || input.Service.Capacity < 1 || input.Staff.Any(s => s.Duration <= TimeSpan.Zero))
        {
            throw new ArgumentException("A service lasts longer than nothing and has room for at least one.", nameof(input));
        }

        if (input.Policy.SlotMode == SlotMode.Grid && input.Policy.SlotGranularityMinutes <= 0)
        {
            throw new ArgumentException("A slot grid needs a positive granularity.", nameof(input));
        }

        var local = input.BusinessHours.Concat(input.Holidays)
            .Concat(input.Staff.SelectMany(s => s.Working.Concat(s.Breaks ?? []).Concat(s.TimeOff ?? [])));
        if (local.Any(r => r.Start.Kind != DateTimeKind.Unspecified || r.End.Kind != DateTimeKind.Unspecified))
        {
            throw new ArgumentException("Hours, breaks, time off and holidays are local wall-clock times (BR-05): DateTimeKind.Unspecified.", nameof(input));
        }

        if (input.Bookings.Any(b => new[] { b.StartUtc, b.EndUtc, b.OccupiedStartUtc, b.OccupiedEndUtc }.Any(t => t.Kind != DateTimeKind.Utc)))
        {
            throw new ArgumentException("Bookings are UTC instants (BR-06): DateTimeKind.Utc.", nameof(input));
        }
    }
}
