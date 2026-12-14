using Microsoft.EntityFrameworkCore;
using Slotly.Api.Errors;
using Slotly.Api.Tenancy;
using Slotly.Domain.Tenancy;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Api.Endpoints;

public sealed record BookingPageResponse(string Id, string BusinessName, string AccentColorHex, string TimeZoneId, BookingPageStyle Style);

public static class PublicBookingPageEndpoints
{
    /// <summary>
    /// The shopfront's tenant header, read anonymously from the booking page's own host
    /// (<c>nadia.slotly.app</c> or a verified custom domain). The Tenants query filter limits the read
    /// to the resolved tenant, so there is no id in the route to tamper with.
    /// </summary>
    public static IEndpointRouteBuilder MapPublicBookingPageEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/public/booking-page", async (SlotlyDbContext db, CancellationToken ct) =>
            {
                var page = await db.Tenants.AsNoTracking()
                    .Select(t => new BookingPageResponse(t.PublicId, t.BusinessName, t.AccentColorHex, t.TimeZoneId, t.BookingPageStyle))
                    .SingleOrDefaultAsync(ct);

                return page is null ? ApiProblems.NotFound() : Results.Ok(page);
            })
            .RequireTenant()
            .AllowAnonymous();

        return app;
    }
}
