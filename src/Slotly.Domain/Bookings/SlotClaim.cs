using Slotly.Domain.Scheduling.Availability;

namespace Slotly.Domain.Bookings;

public enum SlotClaimStatus
{
    Granted,

    /// <summary>The staff member has another booking then (BR-03).</summary>
    StaffTaken,

    /// <summary>The staff member is free, but a room, chair or machine it needs is not (BR-02).</summary>
    ResourceTaken,

    /// <summary>The group class has no place left (BR-11).</summary>
    ClassFull,

    /// <summary>The lock could not be had in time: nothing is known about the slot.</summary>
    Busy,
}

/// <summary>What a booking wants to occupy.</summary>
/// <param name="Occupied">The appointment WITH its buffers (BR-02), in UTC.</param>
public sealed record SlotDemand(
    long StaffId, long ServiceId, int Capacity, DateTime StartUtc, TimeRange Occupied, IReadOnlyList<RequiredResource> Resources);

/// <summary>
/// The decision at the heart of "double booking is impossible" (BR-02, BR-03): may this booking have its time, given
/// the bookings that stand? Pure. What makes it safe is where it is called: inside the lock, on rows read inside the lock.
/// </summary>
/// <param name="ResourceIds">When granted: the instances the booking takes, for its whole occupied interval.</param>
public sealed record SlotClaim(SlotClaimStatus Status, IReadOnlyList<long> ResourceIds)
{
    public static SlotClaim Refused(SlotClaimStatus status) => new(status, []);

    public bool IsGranted => Status == SlotClaimStatus.Granted;

    /// <param name="standing">At least every active booking that overlaps the demand with that staff member or on one of those resources.</param>
    public static SlotClaim Decide(SlotDemand demand, IEnumerable<ExistingBooking> standing)
    {
        ArgumentNullException.ThrowIfNull(demand);

        // A.start < B.end AND B.start < A.end, strict on both sides: a booking may begin at the very instant another ends.
        var overlapping = standing.Where(b => b.Occupied.Overlaps(demand.Occupied)).ToList();
        var withStaff = overlapping.Where(b => b.StaffId == demand.StaffId).ToList();

        // The one overlap that is not a conflict: joining the same group class, which has places (FR-4.6).
        var session = demand.Capacity > 1
            ? withStaff.Where(b => b.ServiceId == demand.ServiceId && b.StartUtc == demand.StartUtc).ToList()
            : [];
        if (withStaff.Count > session.Count)
        {
            return Refused(SlotClaimStatus.StaffTaken);
        }

        if (session.Count >= demand.Capacity)
        {
            return Refused(SlotClaimStatus.ClassFull);
        }

        var others = overlapping.Except(session).ToList();
        var taken = new List<long>();
        foreach (var required in demand.Resources.OrderBy(r => r.ResourceTypeId))
        {
            var free = required.InstanceIds
                .Where(id => !others.Any(b => b.Holds(id)))
                .OrderByDescending(id => session.Any(b => b.Holds(id))) // a class stays in the room it is in
                .ThenBy(id => id)
                .Take(required.Quantity)
                .ToList();
            if (free.Count < required.Quantity)
            {
                return Refused(SlotClaimStatus.ResourceTaken);
            }

            taken.AddRange(free);
        }

        return new SlotClaim(SlotClaimStatus.Granted, taken);
    }
}
