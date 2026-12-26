using Microsoft.EntityFrameworkCore;
using Slotly.Api.Errors;
using Slotly.Api.Tenancy;
using Slotly.Application.Abstractions.Storage;
using Slotly.Domain.Common;
using Slotly.Domain.Scheduling;
using Slotly.Domain.Tenancy;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Api.Endpoints;

public sealed record BookingPageHours(DayOfWeek Day, string? Open, string? Close, bool IsClosed);

public sealed record BookingPageLocation(string Id, string Name, string TimeZoneId, string? Phone, IReadOnlyList<BookingPageHours> Hours);

public sealed record BookingPageService(
    string Id,
    string? Category,
    string Name,
    string? Description,
    int DurationMinutes,
    int BufferBeforeMinutes,
    int BufferAfterMinutes,
    decimal Price,
    DeliveryMode DeliveryMode);

public sealed record BookingPageStaff(string Id, string DisplayName, IReadOnlyList<string> ServiceIds);

public sealed record BookingPagePolicy(int MinLeadTimeMinutes, int MaxHorizonDays, int FreeCancellationHours, bool AllowOnlineReschedule);

/// <summary>
/// The booking page's server-rendered header and catalogue. When the business is suspended or cancelled
/// (BR-13) only the shopfront (name, branding) and a friendly closed message are returned: no services,
/// staff or hours, and <see cref="IsAcceptingBookings"/> is false. The tenant's lifecycle status itself is
/// never exposed to the public.
/// </summary>
public sealed record BookingPageResponse(
    string Id,
    string BusinessName,
    string AccentColorHex,
    string TimeZoneId,
    BookingPageStyle Style,
    string AccentForegroundHex,
    string? LogoUrl,
    string? FaviconUrl,
    bool ShowPoweredBy,
    string CurrencyCode,
    string Locale,
    TimeFormat TimeFormat,
    DateFormat DateFormat,
    DayOfWeek WeekStartsOn,
    bool IsAcceptingBookings,
    string? ClosedMessage,
    IReadOnlyList<BookingPageLocation> Locations,
    IReadOnlyList<BookingPageService> Services,
    IReadOnlyList<BookingPageStaff> Staff,
    BookingPagePolicy? Policy);

public static class PublicBookingPageEndpoints
{
    /// <summary>
    /// The shopfront, read anonymously from the booking page's own host (<c>nadia.slotly.app</c> or a
    /// verified custom domain). Every query is under the resolved tenant's filter, so there is no id in the
    /// route to tamper with.
    /// </summary>
    public static IEndpointRouteBuilder MapPublicBookingPageEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/public/booking-page", GetBookingPageAsync)
            .RequireTenant()
            .AllowAnonymous();

        app.MapGet("/api/public/booking-page/logo", (SlotlyDbContext db, IBrandingAssetStore store, HttpContext http, CancellationToken ct) =>
                ServeAssetAsync(db, store, http, favicon: false, ct))
            .RequireTenant()
            .AllowAnonymous();

        app.MapGet("/api/public/booking-page/favicon", (SlotlyDbContext db, IBrandingAssetStore store, HttpContext http, CancellationToken ct) =>
                ServeAssetAsync(db, store, http, favicon: true, ct))
            .RequireTenant()
            .AllowAnonymous();

        return app;
    }

    private static async Task<IResult> GetBookingPageAsync(SlotlyDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(ct);
        if (tenant is null)
        {
            return ApiProblems.NotFound();
        }

        var (foreground, _) = AccentColor.Foreground(tenant.AccentColorHex);
        var open = TenantLifecycle.AcceptsPublicBookings(tenant.Status);

        IReadOnlyList<BookingPageLocation> locations = [];
        IReadOnlyList<BookingPageService> services = [];
        IReadOnlyList<BookingPageStaff> staff = [];
        BookingPagePolicy? policy = null;

        if (open)
        {
            (locations, services, staff, policy) = await LoadCatalogueAsync(db, clock.GetUtcNow(), ct);
        }

        // Bookable means: open for business, and at least one service someone can actually perform.
        var bookable = open && services.Count > 0 && staff.Any(s => s.ServiceIds.Count > 0);

        return TypedResults.Ok(new BookingPageResponse(
            tenant.PublicId,
            tenant.BusinessName,
            tenant.AccentColorHex,
            tenant.TimeZoneId,
            tenant.BookingPageStyle,
            foreground,
            AssetUrl(tenant.LogoPath, "logo"),
            AssetUrl(tenant.FaviconPath, "favicon"),
            !tenant.RemoveBranding,
            tenant.CurrencyCode,
            tenant.Locale,
            tenant.TimeFormat,
            tenant.DateFormat,
            tenant.WeekStartsOn,
            bookable,
            bookable ? null : $"{tenant.BusinessName} isn't taking online bookings right now. Please contact them directly.",
            locations,
            services,
            staff,
            policy));
    }

    private static async Task<(IReadOnlyList<BookingPageLocation>, IReadOnlyList<BookingPageService>, IReadOnlyList<BookingPageStaff>, BookingPagePolicy?)> LoadCatalogueAsync(
        SlotlyDbContext db, DateTimeOffset nowUtc, CancellationToken ct)
    {
        var locations = await db.Locations.AsNoTracking().Include(l => l.Hours)
            .Where(l => l.IsActive).OrderBy(l => l.DisplayOrder).ToListAsync(ct);

        var today = locations.ToDictionary(l => l.Id, l => IanaTimeZone.LocalDate(l.TimeZoneId, nowUtc));

        var categories = await db.ServiceCategories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var services = await db.Services.AsNoTracking()
            .Where(s => s.IsActive && s.IsBookableOnline).OrderBy(s => s.DisplayOrder).ToListAsync(ct);
        var serviceIds = services.ToDictionary(s => s.Id, s => s.PublicId);

        var staff = await db.StaffMembers.AsNoTracking().Include(s => s.Services).Include(s => s.Schedules)
            .Where(s => s.IsActive && s.IsBookableOnline).OrderBy(s => s.DisplayOrder).ToListAsync(ct);

        var policy = await db.BookingPolicies.AsNoTracking().Where(p => p.LocationId == null)
            .Select(p => new BookingPagePolicy(p.MinLeadTimeMinutes, p.MaxHorizonDays, p.FreeCancellationHours, p.AllowOnlineReschedule))
            .SingleOrDefaultAsync(ct);

        return (
            locations.Select(l => new BookingPageLocation(
                l.PublicId, l.Name, l.TimeZoneId, l.Phone,
                l.Hours.OrderBy(h => h.DayOfWeek).Select(h => new BookingPageHours(h.DayOfWeek, Time(h.OpenTime), Time(h.CloseTime), h.IsClosed)).ToList())).ToList(),
            services.Select(s => new BookingPageService(
                s.PublicId, s.CategoryId is { } c ? categories.GetValueOrDefault(c) : null, s.Name, s.Description,
                s.DurationMinutes, s.BufferBeforeMinutes, s.BufferAfterMinutes, s.Price, s.DeliveryMode)).ToList(),
            // Works here now or later: a schedule that has ended (FR-3.6) no longer makes anyone bookable.
            staff.Where(s => s.Schedules.Any(x => x.IsActive && today.TryGetValue(x.LocationId, out var date) && (x.EffectiveTo is null || x.EffectiveTo >= date))).Select(s => new BookingPageStaff(
                s.PublicId, s.DisplayName,
                s.Services.Where(x => serviceIds.ContainsKey(x.ServiceId)).Select(x => serviceIds[x.ServiceId]).ToList())).ToList(),
            policy);
    }

    private static async Task<IResult> ServeAssetAsync(SlotlyDbContext db, IBrandingAssetStore store, HttpContext http, bool favicon, CancellationToken ct)
    {
        var tenant = await db.Tenants.AsNoTracking()
            .Select(t => new { t.PublicId, Path = favicon ? t.FaviconPath : t.LogoPath })
            .SingleOrDefaultAsync(ct);

        if (tenant?.Path is null || await store.OpenAsync(tenant.PublicId, tenant.Path, ct) is not { } asset)
        {
            return ApiProblems.NotFound();
        }

        // The URL carries a version (?v=...), so a new upload is a new URL and this one can be cached long.
        http.Response.Headers.CacheControl = "public, max-age=86400";
        http.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return TypedResults.Stream(asset.Content, asset.ContentType);
    }

    private static string? AssetUrl(string? path, string kind) =>
        path is null ? null : $"/api/public/booking-page/{kind}?v={Path.GetFileNameWithoutExtension(path).Split('-')[^1]}";

    private static string? Time(TimeOnly? t) => t?.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
}
