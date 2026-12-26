using Microsoft.EntityFrameworkCore;
using Slotly.Application.Abstractions.Identity;
using Slotly.Application.Bookings;
using Slotly.Domain.Bookings;
using Slotly.Domain.Identity;
using Slotly.Infrastructure.Persistence;
using Slotly.Shared.Ids;

namespace Slotly.Infrastructure.Bookings;

/// <summary>Finds bookings for whoever asks, and shows them only what they may see.</summary>
public sealed class BookingReader(SlotlyDbContext db, ICurrentUser user)
{
    /// <summary>FR-9.6: the Staff role reaches its own bookings only. Any other is not found, like one of another tenant.</summary>
    public StaffScope Scope => user.ScopeFor(Permissions.BookingsViewAll, Permissions.BookingsViewOwn);

    /// <summary>Who a change is attributed to. Never the impersonated user: that is in the platform's audit log.</summary>
    public long? ActorId => user.Impersonation is null ? user.TenantUserId : null;

    /// <summary>Tracked, or null when there is none the caller may see.</summary>
    public async Task<Booking?> FindAsync(string? bookingId, CancellationToken ct)
    {
        var scope = Scope;
        if (scope.Kind == StaffScopeKind.None || !PublicIds.IsValid(bookingId))
        {
            return null;
        }

        var booking = await db.Bookings.Include(b => b.Resources).SingleOrDefaultAsync(b => b.PublicId == bookingId, ct);
        return booking is not null && scope.Includes(booking.StaffMemberId) ? booking : null;
    }

    /// <summary>The booking behind a customer's own link (FR-5.7).</summary>
    public async Task<Booking?> FindByTokenAsync(string? manageToken, CancellationToken ct)
    {
        if (!ManageToken.IsWellFormed(manageToken))
        {
            return null;
        }

        var hash = ManageToken.Hash(manageToken!);
        return await db.Bookings.Include(b => b.Resources).SingleOrDefaultAsync(b => b.ManageTokenHash == hash, ct);
    }

    public async Task<BookingView> ViewAsync(long id, CancellationToken ct)
    {
        var row = await (from b in db.Bookings.AsNoTracking()
                         join l in db.Locations on b.LocationId equals l.Id
                         join s in db.Services on b.ServiceId equals s.Id
                         join p in db.StaffMembers on b.StaffMemberId equals p.Id
                         join c in db.Customers on b.CustomerId equals c.Id
                         where b.Id == id
                         select new
                         {
                             Booking = b,
                             LocationId = l.PublicId,
                             l.TimeZoneId,
                             ServiceId = s.PublicId,
                             StaffId = p.PublicId,
                             Customer = new BookingCustomerView(c.PublicId, c.FirstName, c.LastName, c.Phone, c.Email),
                             From = db.Bookings.Where(o => o.Id == b.RescheduledFromBookingId).Select(o => o.PublicId).FirstOrDefault(),
                         }).SingleAsync(ct);
        var resources = await (from h in db.BookingResources
                               join r in db.Resources on h.ResourceId equals r.Id
                               where h.BookingId == id
                               orderby r.Id
                               select r.PublicId).ToListAsync(ct);
        var history = await (from h in db.BookingStatusHistory
                             where h.BookingId == id
                             orderby h.Id
                             select new BookingHistoryView(
                                 h.FromStatus, h.ToStatus, h.Reason,
                                 db.TenantUsers.Where(u => u.Id == h.ChangedById).Select(u => u.PublicId).FirstOrDefault(),
                                 h.ChangedAtUtc)).ToListAsync(ct);

        var booking = row.Booking;
        return new BookingView(
            booking.PublicId, booking.BookingReference, booking.Status, booking.Source, row.LocationId, row.ServiceId, booking.ServiceNameSnapshot,
            row.StaffId, booking.StaffNameSnapshot, row.Customer, booking.StartUtc, booking.EndUtc, booking.OccupiedStartUtc, booking.OccupiedEndUtc,
            booking.StartLocal, booking.EndLocal, row.TimeZoneId, booking.DurationMinutes, booking.BufferBeforeMinutes, booking.BufferAfterMinutes,
            booking.PriceSnapshot, new DepositView(booking.DepositAmount, booking.DepositPaid), resources, booking.CustomerNote,
            user.HasPermission(Permissions.CustomersManage) ? booking.StaffNote : null, booking.CancellationReason, row.From, history);
    }

    public async Task<CustomerBookingView> CustomerViewAsync(Booking booking, CancellationToken ct)
    {
        var location = await db.Locations.Where(l => l.Id == booking.LocationId).Select(l => new { l.Name, l.TimeZoneId }).SingleAsync(ct);
        return new CustomerBookingView(
            booking.BookingReference, booking.Status, booking.ServiceNameSnapshot, booking.StaffNameSnapshot, location.Name, booking.StartUtc,
            booking.EndUtc, booking.StartLocal, location.TimeZoneId, booking.PriceSnapshot, new DepositView(booking.DepositAmount, booking.DepositPaid),
            booking.StartUtc.AddHours(-booking.FreeCancellationHoursSnapshot));
    }
}
