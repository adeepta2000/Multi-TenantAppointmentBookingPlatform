using Slotly.Application.Bookings;

namespace Slotly.Infrastructure.Bookings;

/// <summary>
/// There is no Bookings table until phase 5, so nobody has a future booking and "none" is the true answer.
/// It stops being true the day the table exists: an architecture test then fails the build until this class
/// is replaced by a real query, because a stale "none" would let a staff member be deactivated with
/// customers still booked on them (BR-14).
/// </summary>
public sealed class NoBookingsYet : IStaffBookingReader
{
    public Task<IReadOnlyList<AffectedBooking>> ListUpcomingAsync(long staffMemberId, DateTime nowUtc, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<AffectedBooking>>([]);
}
