namespace Slotly.Application.Bookings;

/// <summary>
/// One booking that a change to its staff member would leave behind: without them (BR-14), or outside their
/// new working hours. Deliberately holds no customer details: the booking's own endpoints decide who may see those.
/// </summary>
/// <param name="OccupiedStartUtc">The start less the buffer before: what the booking really takes out of the day (BR-02).</param>
/// <param name="OccupiedEndUtc">The end plus the buffer after.</param>
public sealed record AffectedBooking(
    string Id,
    string Reference,
    string ServiceName,
    string LocationId,
    DateTime StartUtc,
    DateTime EndUtc,
    DateTime OccupiedStartUtc,
    DateTime OccupiedEndUtc,
    DateTime StartLocal,
    string TimeZoneId);

/// <summary>
/// What the Scheduling module needs to know from the Booking module (BR-14, §4.5): the contract between the two,
/// so neither reads the other's tables.
/// </summary>
public interface IStaffBookingReader
{
    /// <summary>
    /// Every booking of this staff member that still stands (Pending, Confirmed, CheckedIn, InProgress) and
    /// has not ended at <paramref name="nowUtc"/>, earliest first. All of them: never a truncated list.
    /// </summary>
    Task<IReadOnlyList<AffectedBooking>> ListUpcomingAsync(long staffMemberId, DateTime nowUtc, CancellationToken ct);
}
