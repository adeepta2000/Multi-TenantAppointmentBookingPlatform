using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Bookings;

/// <summary>Whose time and which resources are being asked about, and when. Overlap is what counts, not containment.</summary>
public sealed record OccupancyScope(IQueryable<long> StaffIds, IQueryable<long> ResourceIds, DateTime FromUtc, DateTime ToUtc);

/// <summary>A standing booking's persisted occupied interval (BR-02).</summary>
public sealed record OccupancyRow
{
    public long BookingId { get; init; }
    public long StaffMemberId { get; init; }
    public long ServiceId { get; init; }
    public DateTime StartUtc { get; init; }
    public DateTime EndUtc { get; init; }
    public DateTime OccupiedStartUtc { get; init; }
    public DateTime OccupiedEndUtc { get; init; }
}

public sealed record HeldResourceRow
{
    public long BookingId { get; init; }
    public long ResourceId { get; init; }
}

/// <summary>
/// The Booking module's part of the availability inputs. It hands over QUERIES and not rows, so they travel in the
/// same round trip as the rest (spec §2.3) and the Scheduling module still never names a booking table.
/// </summary>
public interface IBookingOccupancySource
{
    /// <summary>
    /// Bookings with status Pending, Confirmed, CheckedIn or InProgress whose occupied interval overlaps the window
    /// and that are with one of the staff, at ANY location, or hold one of the resources, with ANY staff.
    /// </summary>
    IQueryable<OccupancyRow> Bookings(SlotlyDbContext db, OccupancyScope scope);

    /// <summary>Which of the scope's resources those same bookings hold.</summary>
    IQueryable<HeldResourceRow> HeldResources(SlotlyDbContext db, OccupancyScope scope);
}
