using System.Globalization;

namespace Slotly.Domain.Bookings;

/// <summary>
/// The names of the locks a booking takes, in the order it must take them (spec §2.5).
/// <para>
/// Each lock is as narrow as it can be: one staff member or one resource, on one local date. Every booking takes them
/// in the same order: staff by id ascending, then resources by id ascending, dates ascending within each. Two bookings
/// can then wait for each other in one direction only, so they never deadlock.
/// </para>
/// </summary>
public static class BookingLockKeys
{
    public static string ForStaff(long tenantId, long staffId, DateOnly date) =>
        string.Create(CultureInfo.InvariantCulture, $"booking:{tenantId}:{staffId}:{date:yyyy-MM-dd}");

    public static string ForResource(long tenantId, long resourceId, DateOnly date) =>
        string.Create(CultureInfo.InvariantCulture, $"booking:{tenantId}:resource:{resourceId}:{date:yyyy-MM-dd}");

    /// <summary>In lock order, whatever order the ids are given in. Ids are compared as numbers: as text, 10 would come before 9.</summary>
    public static IReadOnlyList<string> InOrder(long tenantId, IEnumerable<long> staffIds, IEnumerable<long> resourceIds, IReadOnlyCollection<DateOnly> dates) =>
    [
        .. from id in staffIds.Distinct().Order() from date in dates.Distinct().Order() select ForStaff(tenantId, id, date),
        .. from id in resourceIds.Distinct().Order() from date in dates.Distinct().Order() select ForResource(tenantId, id, date),
    ];
}
