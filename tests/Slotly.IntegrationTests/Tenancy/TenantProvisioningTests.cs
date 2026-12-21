using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Slotly.Application.Tenancy;
using Slotly.Domain.Identity;
using Slotly.Domain.Notifications;
using Slotly.Domain.Tenancy;
using Slotly.IntegrationTests.Support;

namespace Slotly.IntegrationTests.Tenancy;

/// <summary>
/// FR-1.1 and the §1.8 success criterion: signup produces a LIVE, BOOKABLE page, not an empty shell. Every
/// test goes through the real HTTP signup endpoint and inspects both the database and the public page.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class TenantProvisioningTests(SqlServerDatabaseFixture db, SlotlyApiFixture fixture) : IClassFixture<SlotlyApiFixture>
{
    private readonly SlotlyApiFactory _api = fixture.Api;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Provisioning_creates_a_complete_working_tenant_with_a_bookable_page()
    {
        var slug = SignupClient.UniqueSlug("glow");
        var clock = Stopwatch.StartNew();

        var tenant = await _api.SignupAsync(SignupClient.Request(BusinessType.Salon, slug, "Glow Salon & Spa"), Ct);
        var page = await _api.BookingPageAsync(tenant.Host, Ct);
        clock.Stop();

        // The shopfront is live and bookable straight after signup: two requests, well under five minutes.
        Assert.True(page.IsAcceptingBookings, page.ClosedMessage);
        Assert.Null(page.ClosedMessage);
        Assert.Equal("Glow Salon & Spa", page.BusinessName);
        Assert.Equal(BookingPageStyle.Warm, page.Style);
        Assert.Equal("#6D28D9", page.AccentColorHex);
        Assert.Equal("#FFFFFF", page.AccentForegroundHex);
        Assert.Equal(5, page.Services.Count);
        Assert.Contains(page.Services, s => s is { Name: "Haircut", DurationMinutes: 45, Price: 4200m });
        Assert.Contains(page.Services, s => s is { Name: "Hair colour", DurationMinutes: 120 });
        var location = Assert.Single(page.Locations);
        Assert.Equal("Asia/Dhaka", location.TimeZoneId);
        Assert.True(location.Hours.Single(h => h.Day == DayOfWeek.Friday).IsClosed);
        Assert.Equal(("10:00", "20:00"), (location.Hours.Single(h => h.Day == DayOfWeek.Saturday).Open, location.Hours.Single(h => h.Day == DayOfWeek.Saturday).Close));
        var staff = Assert.Single(page.Staff);
        Assert.Equal("Nadia", staff.DisplayName);
        Assert.Equal(page.Services.Select(s => s.Id).Order(), staff.ServiceIds.Order());
        Assert.Equal(new BookingPagePolicyExpectation(60, 60, 24), new BookingPagePolicyExpectation(page.Policy!.MinLeadTimeMinutes, page.Policy.MaxHorizonDays, page.Policy.FreeCancellationHours));
        Assert.True(clock.Elapsed < TimeSpan.FromMinutes(5));

        // And in the database: everything FR-1.1 lists, all under this tenant.
        await using var context = db.CreateContext(tenant.TenantId);
        var row = await context.Tenants.SingleAsync(Ct);
        Assert.Equal((slug, TenantStatus.Trial, "Asia/Dhaka", "BDT", "bn-BD", DayOfWeek.Saturday),
            (row.Slug, row.Status, row.TimeZoneId, row.CurrencyCode, row.Locale, row.WeekStartsOn));
        Assert.InRange(row.TrialEndsAtUtc!.Value, DateTime.UtcNow.AddDays(14).AddMinutes(-5), DateTime.UtcNow.AddDays(14).AddMinutes(5));

        Assert.Equal(7, await context.BusinessHours.CountAsync(Ct));
        Assert.Equal(5, await context.ServiceLocations.CountAsync(Ct));
        Assert.Equal(2, await context.ServiceCategories.CountAsync(Ct));
        var policy = await context.BookingPolicies.SingleAsync(Ct);
        Assert.Null(policy.LocationId);
        Assert.Equal(DefaultNotificationTemplates.Templates.Count, await context.NotificationTemplates.CountAsync(Ct));
        Assert.Equal(DefaultNotificationTemplates.Settings.Count, await context.NotificationSettings.CountAsync(Ct));
        Assert.True(await context.NotificationSettings.AnyAsync(s => s.EventKey == NotificationEvents.BookingConfirmed && s.Channel == NotificationChannel.Email && s.IsEnabled, Ct));

        var roles = await context.Roles.Where(r => r.IsSystem).Select(r => r.Name).ToListAsync(Ct);
        Assert.Equal(SystemRoles.PermissionsByRole.Keys.Order(), roles.Order());

        var owner = await context.TenantUsers.Include(u => u.Roles).ThenInclude(r => r.Role).SingleAsync(Ct);
        var staffRow = await context.StaffMembers.Include(s => s.Services).Include(s => s.Schedules).SingleAsync(Ct);
        Assert.True(owner.IsOwner);
        Assert.Equal(tenant.OwnerEmail, owner.Email);
        Assert.Equal(SystemRoles.Owner, Assert.Single(owner.Roles).Role.Name);
        Assert.Equal(staffRow.Id, owner.StaffMemberId); // "it's just me": the owner is the bookable person
        Assert.Equal(5, staffRow.Services.Count);
        Assert.Equal(6, staffRow.Schedules.Count);   // open six days, closed on Friday

        // The session returned by signup is a real, working sign-in.
        using var me = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.DashboardHost, "/api/me", bearer: tenant.Token, ct: Ct);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Theory]
    [InlineData(BusinessType.Clinic, "Europe/London", new[] { "Check-up", "Scale and polish", "Filling" }, BookingPageStyle.Clinical)]
    [InlineData(BusinessType.Tutor, "America/New_York", new[] { "Tutoring session" }, BookingPageStyle.Clean)]
    public async Task The_starter_service_set_matches_the_business_type(BusinessType type, string zone, string[] expected, BookingPageStyle style)
    {
        var tenant = await _api.SignupAsync(SignupClient.Request(type, SignupClient.UniqueSlug(type.ToString().ToLowerInvariant()), timeZoneId: zone), Ct);
        var page = await _api.BookingPageAsync(tenant.Host, Ct);

        Assert.True(page.IsAcceptingBookings);
        Assert.Equal(expected, page.Services.Select(s => s.Name));
        Assert.Equal(style, page.Style);
        Assert.Equal(zone, Assert.Single(page.Locations).TimeZoneId);
        if (type == BusinessType.Tutor)
        {
            Assert.Equal(60, Assert.Single(page.Services).DurationMinutes);
            Assert.Equal("USD", page.CurrencyCode);
            Assert.Equal(TimeFormat.TwelveHour, page.TimeFormat);
        }
        else
        {
            Assert.Equal("GBP", page.CurrencyCode);
            Assert.Equal(TimeFormat.TwentyFourHour, page.TimeFormat);
        }
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("api")]
    [InlineData("slotly-help")]
    public async Task A_reserved_slug_is_rejected(string reserved)
    {
        var request = SignupClient.Request(slug: reserved);
        using var response = await _api.TrySignupAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("slug.reserved", await response.ProblemCodeAsync(Ct));

        // Nothing was created.
        Assert.False(await _api.ResolutionStore.SlugExistsAsync(reserved, Ct));
    }

    [Fact]
    public async Task A_duplicate_slug_is_rejected()
    {
        using var response = await _api.TrySignupAsync(SignupClient.Request(slug: SqlServerDatabaseFixture.TenantASlug), Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("slug.taken", await response.ProblemCodeAsync(Ct));
    }

    [Fact]
    public async Task A_duplicate_slug_differing_only_in_case_is_rejected()
    {
        var slug = SignupClient.UniqueSlug("dupe");
        await _api.SignupAsync(SignupClient.Request(slug: slug), Ct);

        using var response = await _api.TrySignupAsync(SignupClient.Request(slug: slug.ToUpperInvariant()), Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("slug.taken", await response.ProblemCodeAsync(Ct));
    }

    [Fact]
    public async Task A_slug_derived_from_a_taken_business_name_gets_a_suffix_instead_of_failing()
    {
        // "Nadia Salon" derives "nadia-salon", which Tenant A owns.
        var tenant = await _api.SignupAsync(SignupClient.Request(businessName: "Nadia Salon"), Ct);

        Assert.StartsWith("nadia-salon-", tenant.Slug, StringComparison.Ordinal);
        Assert.True((await _api.BookingPageAsync(tenant.Host, Ct)).IsAcceptingBookings);
    }

    [Fact]
    public async Task Slug_availability_reports_reserved_taken_and_free()
    {
        async Task<SlugAvailability> Check(string slug)
        {
            using var r = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.DashboardHost, $"/api/signup/slug-availability?slug={slug}", ct: Ct);
            return (await r.Content.ReadFromJsonAsync<SlugAvailability>(Ct))!;
        }

        Assert.False((await Check("admin")).Available);
        Assert.False((await Check(SqlServerDatabaseFixture.TenantASlug)).Available);
        Assert.True((await Check(SignupClient.UniqueSlug("free"))).Available);
    }

    [Fact]
    public async Task Signup_is_not_available_on_a_tenant_host()
    {
        using var response = await _api.TrySignupAsync(SignupClient.Request(slug: SignupClient.UniqueSlug("host")), Ct, SlotlyApiFactory.SubdomainOf(SqlServerDatabaseFixture.TenantASlug));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Invalid_signups_name_the_broken_rule_and_create_nothing()
    {
        var slug = SignupClient.UniqueSlug("bad");
        var cases = new (SignupRequest Request, string Code)[]
        {
            (SignupClient.Request(slug: slug) with { TimeZoneId = "Bangladesh Standard Time" }, "timezone.not_iana"),
            (SignupClient.Request(slug: slug) with { Password = "short" }, "password.length"),
            (SignupClient.Request(slug: slug) with { Email = "not-an-email" }, "tenant.owner_email"),
            (SignupClient.Request(slug: slug) with { BusinessType = null }, "tenant.business_type"),
            (SignupClient.Request(slug: slug) with { BusinessName = " " }, "tenant.business_name"),
        };

        foreach (var (request, code) in cases)
        {
            using var response = await _api.TrySignupAsync(request, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(code, await response.ProblemCodeAsync(Ct));
        }

        Assert.False(await _api.ResolutionStore.SlugExistsAsync(slug, Ct));
    }

    [Fact]
    public async Task The_slug_can_change_within_seven_days_and_the_old_address_stops_resolving()
    {
        var tenant = await _api.SignupAsync(SignupClient.Request(slug: SignupClient.UniqueSlug("old")), Ct);
        var newSlug = SignupClient.UniqueSlug("new");

        using var response = await _api.SendAsync(HttpMethod.Put, SlotlyApiFactory.DashboardHost, "/api/tenant/slug", bearer: tenant.Token, json: new ChangeSlugRequest(newSlug), ct: Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(newSlug, (await response.Content.ReadFromJsonAsync<TenantSettingsDto>(Ct))!.Slug);
        using var oldHost = await _api.SendAsync(HttpMethod.Get, tenant.Host, "/api/public/booking-page", ct: Ct);
        Assert.Equal(HttpStatusCode.NotFound, oldHost.StatusCode);
        Assert.True((await _api.BookingPageAsync(SlotlyApiFactory.SubdomainOf(newSlug), Ct)).IsAcceptingBookings);
    }

    [Fact]
    public async Task Slug_change_after_seven_days_is_rejected()
    {
        var tenant = await _api.SignupAsync(SignupClient.Request(slug: SignupClient.UniqueSlug("fixed")), Ct);
        await db.BackdateCreationAsync(tenant.TenantId, TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));

        using var response = await _api.SendAsync(
            HttpMethod.Put, SlotlyApiFactory.DashboardHost, "/api/tenant/slug", bearer: tenant.Token, json: new ChangeSlugRequest(SignupClient.UniqueSlug("late")), ct: Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("slug.immutable", await response.ProblemCodeAsync(Ct));
        await using var context = db.CreateContext(tenant.TenantId);
        Assert.Equal(tenant.Slug, await context.Tenants.Select(t => t.Slug).SingleAsync(Ct));
        Assert.True((await _api.BookingPageAsync(tenant.Host, Ct)).IsAcceptingBookings);
    }

    [Fact]
    public async Task Changing_to_a_taken_slug_is_rejected()
    {
        var tenant = await _api.SignupAsync(SignupClient.Request(slug: SignupClient.UniqueSlug("mine")), Ct);

        using var response = await _api.SendAsync(
            HttpMethod.Put, SlotlyApiFactory.DashboardHost, "/api/tenant/slug", bearer: tenant.Token, json: new ChangeSlugRequest(SqlServerDatabaseFixture.TenantBSlug), ct: Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("slug.taken", await response.ProblemCodeAsync(Ct));
    }

    private sealed record BookingPagePolicyExpectation(int LeadMinutes, int HorizonDays, int FreeCancellationHours);
}
