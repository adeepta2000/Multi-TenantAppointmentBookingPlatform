using Slotly.Domain.Common;

namespace Slotly.Domain.Scheduling.Availability;

/// <summary>Who is asking (BR-08).</summary>
public enum BookingChannel
{
    /// <summary>A customer, on the booking page, the widget or the public API: every policy applies.</summary>
    Public,

    /// <summary>Staff, from the dashboard: they may book closer than the lead time and after the same-day cutoff.</summary>
    Dashboard,
}

/// <summary>What the appointment takes out of the day (BR-02).</summary>
/// <param name="Capacity">1 = individual, more than 1 = group class.</param>
public sealed record SlotService(long ServiceId, TimeSpan Duration, TimeSpan BufferBefore = default, TimeSpan BufferAfter = default, int Capacity = 1)
{
    /// <summary>
    /// FR-4.8: several services one after another, as one block. The buffers BETWEEN two services are part of the
    /// block, since each becomes a booking whose occupied intervals may not overlap (BR-03); only the first
    /// buffer before and the last buffer after stay outside it.
    /// </summary>
    public static SlotService Combine(IReadOnlyList<SlotService> services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Count == 1)
        {
            return services[0];
        }

        if (services.Count == 0 || services.Any(s => s.Capacity > 1))
        {
            throw new DomainException("availability.group_combined", "A group class is booked on its own, not together with other services.");
        }

        var wholeBlock = services.Aggregate(TimeSpan.Zero, (sum, s) => sum + s.BufferBefore + s.Duration + s.BufferAfter);
        var (before, after) = (services[0].BufferBefore, services[^1].BufferAfter);
        return new SlotService(services[0].ServiceId, wholeBlock - before - after, before, after);
    }
}

/// <summary>Somebody qualified for the service. Every range is LOCAL wall-clock time (BR-05).</summary>
/// <param name="Working">The schedule in force on each date, already written out: see <see cref="WeeklyHours.Expand"/>.</param>
/// <param name="TimeOff">Approved time off only.</param>
public sealed record CandidateStaff(
    long StaffId,
    IReadOnlyList<TimeRange> Working,
    IReadOnlyList<TimeRange>? Breaks = null,
    IReadOnlyList<TimeRange>? TimeOff = null)
{
    /// <summary>This person's own duration for the service (FR-3.5). Null = the service's.</summary>
    public TimeSpan? Duration { get; init; }
}

/// <summary>
/// A booking that still stands (Pending, Confirmed, CheckedIn or InProgress), in UTC. The occupied interval is the
/// one PERSISTED on it: its own buffers as they were when it was made, not those of the service now being looked for.
/// </summary>
/// <param name="ResourceIds">The rooms, chairs or machines it holds for the whole occupied interval.</param>
public sealed record ExistingBooking(
    long StaffId,
    long ServiceId,
    DateTime StartUtc,
    DateTime EndUtc,
    DateTime OccupiedStartUtc,
    DateTime OccupiedEndUtc,
    IReadOnlyList<long>? ResourceIds = null)
{
    /// <summary>Lets a booking that is being moved be left out of its own way. The engine does not read it.</summary>
    public long BookingId { get; init; }

    internal TimeRange Occupied => new(OccupiedStartUtc, OccupiedEndUtc);

    internal bool Holds(long resourceId) => ResourceIds is not null && ResourceIds.Contains(resourceId);
}

/// <summary>A resource type the service needs: how many of it, out of which instances at the location (FR-3.9).</summary>
public sealed record RequiredResource(long ResourceTypeId, int Quantity, IReadOnlyList<long> InstanceIds);

/// <summary>
/// Everything the engine knows (FR-4.2). Plain data, loaded by the caller. Local ranges should reach one day past
/// <see cref="From"/> and <see cref="To"/> on both sides, so that an appointment or a buffer crossing midnight at
/// either end is judged by the hours it really runs into.
/// </summary>
public sealed record AvailabilityInput
{
    /// <summary>First local date to offer, inclusive.</summary>
    public required DateOnly From { get; init; }

    /// <summary>Last local date to offer, inclusive.</summary>
    public required DateOnly To { get; init; }

    /// <summary>The LOCATION's IANA zone, which every local range here is read in.</summary>
    public required string TimeZoneId { get; init; }

    public required DateTimeOffset Now { get; init; }
    public required SlotService Service { get; init; }
    public required BookingRules Policy { get; init; }
    public BookingChannel Channel { get; init; } = BookingChannel.Public;

    /// <summary>One entry for a chosen person, all who are qualified for "any staff".</summary>
    public required IReadOnlyList<CandidateStaff> Staff { get; init; }

    /// <summary>The location's hours on each date. LOCAL.</summary>
    public required IReadOnlyList<TimeRange> BusinessHours { get; init; }

    /// <summary>Closures of the location: whole days or parts of one. LOCAL.</summary>
    public IReadOnlyList<TimeRange> Holidays { get; init; } = [];

    /// <summary>Bookings of these staff anywhere, and of ANYBODY who holds one of the required resources. UTC.</summary>
    public IReadOnlyList<ExistingBooking> Bookings { get; init; } = [];

    public IReadOnlyList<RequiredResource> Resources { get; init; } = [];
}

/// <summary>One person free at one time.</summary>
/// <param name="RemainingCapacity">Places left: 1 for an individual appointment, fewer than the capacity once a class has bookings.</param>
public sealed record StaffSlot(long StaffId, DateTime StartUtc, DateTime EndUtc, int RemainingCapacity);

/// <summary>A start time with everybody who is free for it, in the order they were given.</summary>
public sealed record Slot(DateTime StartUtc, IReadOnlyList<StaffSlot> Staff);
