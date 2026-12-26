using Microsoft.EntityFrameworkCore;
using Slotly.Application.Bookings;
using Slotly.Domain.Bookings;
using Slotly.Domain.Scheduling.Availability;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Bookings;

internal static class BookingQueries
{
    /// <summary>
    /// The bookings that take up time somewhere in <c>(fromUtc, toUtc)</c>: strict on both sides, so one that ends as the
    /// window opens is not in it. The one definition of overlap in SQL, for the search and for the booking lock.
    /// <para>
    /// The last two conditions change no result. An overlap says nothing about how long ago a booking may have started,
    /// so without them every search would walk through the whole past; no booking is longer than MaxOccupied.
    /// </para>
    /// </summary>
    public static IQueryable<Booking> Occupying(this IQueryable<Booking> bookings, DateTime fromUtc, DateTime toUtc)
    {
        var (earliest, latest) = (fromUtc - Booking.MaxOccupied, toUtc + Booking.MaxOccupied);
        return bookings.Where(b => BookingStateMachine.Active.Contains(b.Status)
                                   && b.OccupiedStartUtc < toUtc && fromUtc < b.OccupiedEndUtc
                                   && b.OccupiedStartUtc > earliest
                                   && b.StartUtc > earliest && b.StartUtc < latest);
    }
}

/// <summary>What the Booking module tells the Scheduling module: whose time is taken, and who still has customers coming.</summary>
public sealed class BookingOccupancy(SlotlyDbContext db) : IStaffBookingReader, IBookingOccupancySource
{
    public IQueryable<OccupancyRow> Bookings(SlotlyDbContext context, OccupancyScope scope)
    {
        var holding = context.BookingResources.Where(r => scope.ResourceIds.Contains(r.ResourceId)).Select(r => r.BookingId);
        return context.Bookings.AsNoTracking().Occupying(scope.FromUtc, scope.ToUtc)
            .Where(b => scope.StaffIds.Contains(b.StaffMemberId) || holding.Contains(b.Id))
            .Select(b => new OccupancyRow
            {
                BookingId = b.Id,
                StaffMemberId = b.StaffMemberId,
                ServiceId = b.ServiceId,
                StartUtc = b.StartUtc,
                EndUtc = b.EndUtc,
                OccupiedStartUtc = b.OccupiedStartUtc,
                OccupiedEndUtc = b.OccupiedEndUtc,
            });
    }

    public IQueryable<HeldResourceRow> HeldResources(SlotlyDbContext context, OccupancyScope scope)
    {
        var bookings = context.Bookings.Occupying(scope.FromUtc, scope.ToUtc).Select(b => b.Id);
        return context.BookingResources.AsNoTracking()
            .Where(r => scope.ResourceIds.Contains(r.ResourceId) && bookings.Contains(r.BookingId))
            .Select(r => new HeldResourceRow { BookingId = r.BookingId, ResourceId = r.ResourceId });
    }

    public async Task<IReadOnlyList<AffectedBooking>> ListUpcomingAsync(long staffMemberId, DateTime nowUtc, CancellationToken ct) =>
        await (from b in db.Bookings.AsNoTracking()
               join l in db.Locations on b.LocationId equals l.Id
               where b.StaffMemberId == staffMemberId && b.EndUtc > nowUtc && BookingStateMachine.Active.Contains(b.Status)
               orderby b.StartUtc
               select new AffectedBooking(
                   b.PublicId, b.BookingReference, b.ServiceNameSnapshot, l.PublicId, b.StartUtc, b.EndUtc,
                   b.OccupiedStartUtc, b.OccupiedEndUtc, b.StartLocal, l.TimeZoneId)).ToListAsync(ct);
}
