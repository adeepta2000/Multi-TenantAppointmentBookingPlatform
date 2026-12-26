using Microsoft.EntityFrameworkCore;
using Slotly.Application.Scheduling;
using Slotly.Domain.Common;
using Slotly.Domain.Scheduling;
using Slotly.Infrastructure.Persistence;
using Slotly.Shared.Ids;

namespace Slotly.Infrastructure.Scheduling;

internal static class SchedulingSupport
{
    /// <summary>
    /// The row with this public id, or null. Always under the tenant query filter, so another tenant's id is
    /// simply not found, exactly like one that does not exist.
    /// </summary>
    public static async Task<T?> ByPublicIdAsync<T>(this IQueryable<T> rows, string? publicId, CancellationToken ct)
        where T : class, ITenantEntity =>
        PublicIds.IsValid(publicId)
            ? await rows.SingleOrDefaultAsync(e => EF.Property<string>(e, "PublicId") == publicId, ct)
            : null;

    /// <summary>
    /// Resolves the ids of a request list to internal keys, or null when any of them is not found. Repeats
    /// are kept, so the caller's own duplicate rule sees them.
    /// </summary>
    public static async Task<Dictionary<string, long>?> KeysAsync<T>(this IQueryable<T> rows, IEnumerable<string?> publicIds, CancellationToken ct)
        where T : Entity, ITenantEntity
    {
        var wanted = publicIds.Distinct().ToList();
        if (!wanted.All(PublicIds.IsValid))
        {
            return null;
        }

        var found = await rows.AsNoTracking()
            .Where(e => wanted.Contains(EF.Property<string>(e, "PublicId")))
            .Select(e => new { e.Id, PublicId = EF.Property<string>(e, "PublicId") })
            .ToDictionaryAsync(e => e.PublicId, e => e.Id, ct);
        return found.Count == wanted.Count ? found : null;
    }

    /// <summary>
    /// Makes a change to child rows a change to their parent too, so its RowVersion catches two people
    /// editing the same schedule at once. Without it both inserts would land, and the patterns would overlap.
    /// </summary>
    public static void Touch<T>(this SlotlyDbContext db, T parent)
        where T : class, IAuditable =>
        db.Entry(parent).Property(nameof(IAuditable.UpdatedAtUtc)).IsModified = true;

    /// <summary>Request lists may arrive missing or with null entries; the first is empty, the second is an error, never a crash.</summary>
    public static IReadOnlyList<T> Items<T>(IReadOnlyList<T>? items, string code)
        where T : class =>
        items is null ? []
        : items.Any(i => i is null) ? throw new DomainException(code, "The list contains an empty entry.")
        : items;

    public static LocationView ToView(this Location l) => new(
        l.PublicId, l.Name, l.TimeZoneId, l.AddressLine1, l.AddressLine2, l.City, l.Phone, l.Latitude, l.Longitude, l.IsActive, l.DisplayOrder,
        l.Hours.OrderBy(h => h.DayOfWeek).Select(h => new OpeningHoursView(h.DayOfWeek, LocalTime.Text(h.OpenTime), LocalTime.Text(h.CloseTime), h.IsClosed)).ToList(),
        l.Holidays.OrderBy(h => h.HolidayDate).ThenBy(h => h.StartTime).Select(ToView).ToList());

    public static HolidayView ToView(this LocationHoliday h) =>
        new(h.PublicId, h.HolidayDate, h.Name, h.IsFullDay, LocalTime.Text(h.StartTime), LocalTime.Text(h.EndTime));
}
