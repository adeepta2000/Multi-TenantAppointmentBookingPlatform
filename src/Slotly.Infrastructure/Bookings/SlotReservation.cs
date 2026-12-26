using Microsoft.EntityFrameworkCore;
using Slotly.Domain.Bookings;
using Slotly.Domain.Scheduling.Availability;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Bookings;

/// <summary>
/// The one way to get time on the calendar (BR-03, spec §2.5): lock, read again, decide. Every path that creates or moves
/// a booking goes through here, inside the transaction that then writes the booking.
/// </summary>
public sealed class SlotReservation(SlotlyDbContext db, BookingSlotLock locks)
{
    /// <summary>
    /// When granted, the time and the resources are the caller's until its transaction ends. When refused, the caller
    /// rolls back.
    /// </summary>
    /// <param name="movingBookingId">The booking being rescheduled: its own old time is not in its way.</param>
    public async Task<SlotClaim> ClaimAsync(SlotDemand demand, long? movingBookingId, CancellationToken ct)
    {
        // Every instance that could be chosen is locked, not only the one that will be. Which one is free is known only
        // once nobody else can take it, and going back for another lock then would break the lock order.
        var resourceIds = demand.Resources.SelectMany(r => r.InstanceIds).Distinct().ToList();
        if (!await locks.AcquireAsync([demand.StaffId], resourceIds, await LocalDatesAsync(demand.Occupied, ct), ct))
        {
            return SlotClaim.Refused(SlotClaimStatus.Busy);
        }

        // THE check. What was read before the lock may be out of date by now; whoever held the lock has committed.
        return SlotClaim.Decide(demand, await StandingAsync(demand, resourceIds, movingBookingId, ct));
    }

    private async Task<List<ExistingBooking>> StandingAsync(SlotDemand demand, List<long> resourceIds, long? movingBookingId, CancellationToken ct)
    {
        var occupying = db.Bookings.AsNoTracking().Occupying(demand.Occupied.Start, demand.Occupied.End).Where(b => b.Id != movingBookingId);
        var withStaff = await occupying.Where(b => b.StaffMemberId == demand.StaffId).ToListAsync(ct);
        if (resourceIds.Count == 0)
        {
            return withStaff.Select(b => ToExisting(b, [])).ToList();
        }

        // Of ANY staff member: a colleague may be in the room.
        var held = await (from r in db.BookingResources.AsNoTracking()
                          join b in occupying on r.BookingId equals b.Id
                          where resourceIds.Contains(r.ResourceId)
                          select new { Booking = b, r.ResourceId }).ToListAsync(ct);
        var resourcesOf = held.ToLookup(h => h.Booking.Id, h => h.ResourceId);
        return withStaff.Concat(held.Select(h => h.Booking)).DistinctBy(b => b.Id).Select(b => ToExisting(b, resourcesOf[b.Id].ToList())).ToList();
    }

    /// <summary>
    /// The local dates the occupied interval touches: one, or two when it runs past midnight, and then both are locked.
    /// On the BUSINESS's calendar, which all its locations share. One person may work at locations in two time zones, where
    /// the same hour can fall on different dates; by each location's own date the two bookings would take different locks.
    /// </summary>
    private async Task<IReadOnlyCollection<DateOnly>> LocalDatesAsync(TimeRange occupied, CancellationToken ct)
    {
        var clock = new LocationClock(await db.Tenants.Select(t => t.TimeZoneId).SingleAsync(ct));
        var (first, last) = (clock.LocalDate(occupied.Start), clock.LocalDate(occupied.End.AddTicks(-1)));
        return first == last ? [first] : [first, last];
    }

    private static ExistingBooking ToExisting(Booking b, IReadOnlyList<long> resourceIds) =>
        new(b.StaffMemberId, b.ServiceId, b.StartUtc, b.EndUtc, b.OccupiedStartUtc, b.OccupiedEndUtc, resourceIds) { BookingId = b.Id };
}
