using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Slotly.Api.Identity;
using Slotly.Application.Tenancy;
using Slotly.Domain.Tenancy;
using Slotly.IntegrationTests.Support;

namespace Slotly.IntegrationTests.Tenancy;

/// <summary>
/// FR-1.6 lifecycle, BR-13 suspension, FR-1.7 export and hard deletion, FR-1.4 settings and FR-1.5 branding,
/// end to end over HTTP against tenants created by the real signup.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class TenantLifecycleTests(SqlServerDatabaseFixture db, SlotlyApiFixture fixture) : IClassFixture<SlotlyApiFixture>
{
    private const string Dashboard = SlotlyApiFactory.DashboardHost;

    private static readonly byte[] PngLogo = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52];

    private readonly SlotlyApiFactory _api = fixture.Api;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ------------------------------------------------------------------------------------------
    // BR-13: a suspended tenant's data is still readable by its owner, but it is not bookable publicly
    // ------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_suspended_tenant_is_readable_by_its_owner_but_not_bookable_publicly()
    {
        var tenant = await _api.SignupAsync(SignupClient.Request(BusinessType.Salon, SignupClient.UniqueSlug("paused")), Ct);
        Assert.True((await _api.BookingPageAsync(tenant.Host, Ct)).IsAcceptingBookings);

        await SuspendAsync(tenant);

        // Not bookable publicly: the page shows a friendly closed message and no catalogue.
        var page = await _api.BookingPageAsync(tenant.Host, Ct);
        Assert.False(page.IsAcceptingBookings);
        Assert.Contains("isn't taking online bookings", page.ClosedMessage, StringComparison.Ordinal);
        Assert.Empty(page.Services);
        Assert.Empty(page.Staff);
        Assert.Empty(page.Locations);

        // Anonymous writes on the booking host are refused with the closed message.
        using var publicWrite = await _api.SendAsync(HttpMethod.Post, tenant.Host, "/api/public/booking-page", json: new { }, ct: Ct);
        Assert.Equal(HttpStatusCode.Forbidden, publicWrite.StatusCode);
        Assert.Equal("tenant.closed", await publicWrite.ProblemCodeAsync(Ct));

        // The owner can still sign in, fresh, and read everything.
        var session = await _api.LoginAsync(tenant.Slug, tenant.OwnerEmail, tenant.Password, Ct);
        using var settings = await _api.SendAsync(HttpMethod.Get, Dashboard, "/api/tenant/settings", bearer: session.AccessToken, ct: Ct);
        Assert.Equal(HttpStatusCode.OK, settings.StatusCode);
        Assert.Equal(TenantStatus.Suspended, (await settings.Content.ReadFromJsonAsync<TenantSettingsDto>(Ct))!.Status);

        using var team = await _api.SendAsync(HttpMethod.Get, Dashboard, "/api/users", bearer: session.AccessToken, ct: Ct);
        Assert.Equal(HttpStatusCode.OK, team.StatusCode);

        var export = await ExportAsync(session.AccessToken);
        Assert.Contains("Haircut", export["csv/services.csv"], StringComparison.Ordinal);

        // ...but cannot change anything.
        using var write = await _api.SendAsync(HttpMethod.Put, Dashboard, "/api/tenant/settings", bearer: session.AccessToken,
            json: new UpdateTenantSettingsRequest("Europe/London", null, null, null, null, null), ct: Ct);
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        Assert.Equal("tenant.read_only", await write.ProblemCodeAsync(Ct));

        // All data preserved.
        await using (var context = db.CreateContext(tenant.TenantId))
        {
            Assert.Equal(5, await context.Services.CountAsync(Ct));
            Assert.Equal(1, await context.StaffMembers.CountAsync(Ct));
            Assert.Equal("Asia/Dhaka", await context.Tenants.Select(t => t.TimeZoneId).SingleAsync(Ct));
        }

        // Reinstated, the same page is bookable again with the same catalogue.
        await PlatformAsync(tenant, "reinstatement");
        Assert.Equal(5, (await _api.BookingPageAsync(tenant.Host, Ct)).Services.Count);
    }

    [Fact]
    public async Task Only_a_super_admin_can_suspend_and_a_reason_is_required()
    {
        var tenant = await _api.SignupAsync(SignupClient.Request(slug: SignupClient.UniqueSlug("guard")), Ct);
        var support = await _api.PlatformLoginAsync(db.Support, Ct);
        var superAdmin = await _api.PlatformLoginAsync(db.SuperAdmin, Ct);
        var path = $"/api/platform/tenants/{tenant.Signup.TenantId}/suspension";

        using var asSupport = await _api.SendAsync(HttpMethod.Post, Dashboard, path, bearer: support, json: new LifecycleChangeRequest("Chargeback under review"), ct: Ct);
        using var noReason = await _api.SendAsync(HttpMethod.Post, Dashboard, path, bearer: superAdmin, json: new LifecycleChangeRequest("x"), ct: Ct);
        using var asTenant = await _api.SendAsync(HttpMethod.Post, Dashboard, path, bearer: tenant.Token, json: new LifecycleChangeRequest("Chargeback under review"), ct: Ct);

        Assert.Equal(HttpStatusCode.Forbidden, asSupport.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, asTenant.StatusCode);
        Assert.True((await _api.BookingPageAsync(tenant.Host, Ct)).IsAcceptingBookings);
    }

    // ------------------------------------------------------------------------------------------
    // FR-1.7: cancellation, the 30-day wait, the typed confirmation, and what hard deletion leaves
    // ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Hard_deletion_waits_30_days_after_cancellation_needs_the_typed_phrase_and_removes_everything()
    {
        var tenant = await _api.SignupAsync(SignupClient.Request(BusinessType.Clinic, SignupClient.UniqueSlug("gone")), Ct);
        int rolesOfA;
        await using (var asA = db.CreateContext(db.TenantA))
        {
            rolesOfA = await asA.Roles.CountAsync(Ct);
        }

        using var tooSoonToDelete = await DeleteAsync(tenant, $"permanently delete {tenant.Slug}");
        Assert.Equal("tenant.deletion_requires_cancellation", await tooSoonToDelete.ProblemCodeAsync(Ct));

        using var cancel = await _api.SendAsync(HttpMethod.Post, Dashboard, "/api/tenant/cancellation", bearer: tenant.Token, ct: Ct);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.False((await _api.BookingPageAsync(tenant.Host, Ct)).IsAcceptingBookings);

        using var early = await DeleteAsync(tenant, $"permanently delete {tenant.Slug}");
        Assert.Equal(HttpStatusCode.BadRequest, early.StatusCode);
        Assert.Equal("tenant.deletion_too_early", await early.ProblemCodeAsync(Ct));

        await db.BackdateCancellationAsync(tenant.TenantId, TimeSpan.FromDays(30) + TimeSpan.FromMinutes(1));

        using var wrongPhrase = await DeleteAsync(tenant, "delete");
        Assert.Equal(HttpStatusCode.BadRequest, wrongPhrase.StatusCode);
        Assert.Equal("tenant.deletion_confirmation", await wrongPhrase.ProblemCodeAsync(Ct));

        // Still fully intact after every refusal.
        await using (var context = db.CreateContext(tenant.TenantId))
        {
            Assert.Equal(3, await context.Services.CountAsync(Ct));
        }

        using var deleted = await DeleteAsync(tenant, $"permanently delete {tenant.Slug}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        await using (var context = db.CreateContext(tenant.TenantId))
        {
            Assert.Equal(0, await context.Services.CountAsync(Ct));
            Assert.Equal(0, await context.ServiceLocations.CountAsync(Ct));
            Assert.Equal(0, await context.ServiceCategories.CountAsync(Ct));
            Assert.Equal(0, await context.Locations.CountAsync(Ct));
            Assert.Equal(0, await context.BusinessHours.CountAsync(Ct));
            Assert.Equal(0, await context.StaffMembers.CountAsync(Ct));
            Assert.Equal(0, await context.StaffSchedules.CountAsync(Ct));
            Assert.Equal(0, await context.StaffServices.CountAsync(Ct));
            Assert.Equal(0, await context.BookingPolicies.CountAsync(Ct));
            Assert.Equal(0, await context.NotificationTemplates.CountAsync(Ct));
            Assert.Equal(0, await context.NotificationSettings.CountAsync(Ct));
            Assert.Equal(0, await context.TenantUsers.CountAsync(Ct));
            Assert.Equal(0, await context.Roles.CountAsync(Ct));
            Assert.Equal(0, await context.RolePermissions.CountAsync(Ct));
            Assert.Equal(0, await context.RefreshTokens.CountAsync(Ct));

            var tombstone = await context.Tenants.SingleAsync(Ct);
            Assert.Equal(TenantStatus.Deleted, tombstone.Status);
            Assert.Equal("Deleted business", tombstone.BusinessName);
            Assert.DoesNotContain("example.test", tombstone.OwnerEmail, StringComparison.Ordinal);
            Assert.Null(tombstone.OwnerPhone);
        }

        // The business is gone from the outside, and its address cannot be claimed by someone else.
        using var page = await _api.SendAsync(HttpMethod.Get, tenant.Host, "/api/public/booking-page", ct: Ct);
        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        using var login = await _api.TryLoginAsync(tenant.Slug, tenant.OwnerEmail, tenant.Password, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        using var reclaim = await _api.TrySignupAsync(SignupClient.Request(slug: tenant.Slug), Ct);
        Assert.Equal(HttpStatusCode.Conflict, reclaim.StatusCode);

        // Another tenant's data was not touched.
        await using var stillA = db.CreateContext(db.TenantA);
        Assert.Equal(rolesOfA, await stillA.Roles.CountAsync(Ct));
    }

    [Fact]
    public async Task A_cancelled_trial_can_be_reactivated_by_its_owner()
    {
        var tenant = await _api.SignupAsync(SignupClient.Request(slug: SignupClient.UniqueSlug("back")), Ct);
        using var cancel = await _api.SendAsync(HttpMethod.Post, Dashboard, "/api/tenant/cancellation", bearer: tenant.Token, ct: Ct);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

        using var reactivate = await _api.SendAsync(HttpMethod.Post, Dashboard, "/api/tenant/reactivation", bearer: tenant.Token, ct: Ct);

        Assert.Equal(HttpStatusCode.OK, reactivate.StatusCode);
        Assert.Equal(TenantStatus.Trial, (await reactivate.Content.ReadFromJsonAsync<TenantSettingsDto>(Ct))!.Status);
        Assert.True((await _api.BookingPageAsync(tenant.Host, Ct)).IsAcceptingBookings);
    }

    [Fact]
    public async Task Whole_business_actions_are_the_owners_alone()
    {
        // A's admin has every permission except billing, and is still not the owner.
        var admin = await _api.LoginAsync(SqlServerDatabaseFixture.TenantASlug, db.AdminOfA.Email, db.AdminOfA.Password, Ct);

        foreach (var (method, path) in new[] { (HttpMethod.Get, "/api/tenant/export"), (HttpMethod.Post, "/api/tenant/cancellation"), (HttpMethod.Post, "/api/tenant/deletion") })
        {
            using var response = await _api.SendAsync(method, Dashboard, path, bearer: admin.AccessToken, json: method == HttpMethod.Post ? new HardDeleteRequest("x") : null, ct: Ct);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("tenant.owner_only", await response.ProblemCodeAsync(Ct));
        }

        await using var context = db.CreateContext(db.TenantA);
        Assert.NotEqual(TenantStatus.Cancelled, await context.Tenants.Select(t => t.Status).SingleAsync(Ct));
    }

    [Fact]
    public async Task The_export_holds_JSON_and_CSV_with_public_ids_and_no_secrets()
    {
        var tenant = await _api.SignupAsync(SignupClient.Request(BusinessType.Salon, SignupClient.UniqueSlug("export"), "=HYPERLINK(\"x\") Salon"), Ct);

        var files = await ExportAsync(tenant.Token);

        Assert.Contains("data.json", files.Keys);
        Assert.Contains("csv/services.csv", files.Keys);
        Assert.Contains("csv/users.csv", files.Keys);
        using var json = JsonDocument.Parse(files["data.json"]);
        Assert.Equal("slotly-tenant-export/v1", json.RootElement.GetProperty("format").GetString());
        Assert.Equal(tenant.Signup.TenantId, json.RootElement.GetProperty("business").GetProperty("id").GetString());
        Assert.Equal(5, json.RootElement.GetProperty("tables").GetProperty("services").GetArrayLength());

        var everything = string.Concat(files.Values);
        Assert.DoesNotContain("PBKDF2", everything, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", everything, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain($"\"{tenant.TenantId}\"", everything, StringComparison.Ordinal);

        // A business name that is a spreadsheet formula is neutralised in the CSV.
        Assert.Contains("\"'=HYPERLINK(\"\"x\"\") Salon\"", files["csv/business.csv"], StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------------------------------
    // FR-1.4 settings and FR-1.5 branding
    // ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Settings_update_timezone_currency_locale_week_start_and_formats()
    {
        var tenant = await _api.SignupAsync(SignupClient.Request(slug: SignupClient.UniqueSlug("settings")), Ct);

        using var response = await _api.SendAsync(HttpMethod.Put, Dashboard, "/api/tenant/settings", bearer: tenant.Token,
            json: new UpdateTenantSettingsRequest("Europe/London", "GBP", "en-GB", DayOfWeek.Monday, TimeFormat.TwentyFourHour, DateFormat.YearMonthDay), ct: Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var settings = (await response.Content.ReadFromJsonAsync<TenantSettingsDto>(Ct))!;
        Assert.Equal(("Europe/London", "GBP", "en-GB", DayOfWeek.Monday, TimeFormat.TwentyFourHour, DateFormat.YearMonthDay),
            (settings.TimeZoneId, settings.CurrencyCode, settings.Locale, settings.WeekStartsOn, settings.TimeFormat, settings.DateFormat));
        Assert.True(settings.SlugChangeable);

        using var bad = await _api.SendAsync(HttpMethod.Put, Dashboard, "/api/tenant/settings", bearer: tenant.Token,
            json: new UpdateTenantSettingsRequest("+06:00", null, null, null, null, null), ct: Ct);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("timezone.not_iana", await bad.ProblemCodeAsync(Ct));
    }

    [Fact]
    public async Task Branding_sets_accent_style_logo_and_refuses_unreadable_colours_and_svg()
    {
        var tenant = await _api.SignupAsync(SignupClient.Request(slug: SignupClient.UniqueSlug("brand")), Ct);

        using var unreadable = await _api.SendAsync(HttpMethod.Put, Dashboard, "/api/tenant/branding", bearer: tenant.Token,
            json: new UpdateTenantBrandingRequest("#808080", null), ct: Ct);
        Assert.Equal(HttpStatusCode.BadRequest, unreadable.StatusCode);
        Assert.Equal("tenant.accent_contrast", await unreadable.ProblemCodeAsync(Ct));

        using var branding = await _api.SendAsync(HttpMethod.Put, Dashboard, "/api/tenant/branding", bearer: tenant.Token,
            json: new UpdateTenantBrandingRequest("#FDE047", BookingPageStyle.Clinical), ct: Ct);
        var dto = (await branding.Content.ReadFromJsonAsync<TenantBrandingDto>(Ct))!;
        Assert.Equal(("#FDE047", "#18181B", BookingPageStyle.Clinical), (dto.AccentColorHex, dto.AccentForegroundHex, dto.BookingPageStyle));
        Assert.True(dto.AccentContrast >= 4.5);

        using var svg = await UploadAsync(tenant, "logo", Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" onload=\"alert(1)\"/>"));
        Assert.Equal(HttpStatusCode.BadRequest, svg.StatusCode);
        Assert.Equal("branding.image_type", await svg.ProblemCodeAsync(Ct));

        using var logo = await UploadAsync(tenant, "logo", PngLogo);
        Assert.Equal(HttpStatusCode.OK, logo.StatusCode);
        Assert.True((await logo.Content.ReadFromJsonAsync<TenantBrandingDto>(Ct))!.HasLogo);

        var page = await _api.BookingPageAsync(tenant.Host, Ct);
        Assert.Equal(("#FDE047", "#18181B"), (page.AccentColorHex, page.AccentForegroundHex));
        Assert.NotNull(page.LogoUrl);
        using var served = await _api.SendAsync(HttpMethod.Get, tenant.Host, page.LogoUrl, ct: Ct);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal("image/png", served.Content.Headers.ContentType!.MediaType);
        Assert.Equal(PngLogo, await served.Content.ReadAsByteArrayAsync(Ct));

        // Another tenant's host never serves this logo.
        using var elsewhere = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.SubdomainOf(SqlServerDatabaseFixture.TenantBSlug), page.LogoUrl, ct: Ct);
        Assert.Equal(HttpStatusCode.NotFound, elsewhere.StatusCode);
    }

    // ------------------------------------------------------------------------------------------

    private async Task SuspendAsync(ProvisionedForTest tenant) => await PlatformAsync(tenant, "suspension");

    private async Task PlatformAsync(ProvisionedForTest tenant, string action)
    {
        var token = await _api.PlatformLoginAsync(db.SuperAdmin, Ct);
        using var response = await _api.SendAsync(HttpMethod.Post, Dashboard, $"/api/platform/tenants/{tenant.Signup.TenantId}/{action}",
            bearer: token, json: new LifecycleChangeRequest("Integration test: lifecycle check"), ct: Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{action}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
    }

    private Task<HttpResponseMessage> DeleteAsync(ProvisionedForTest tenant, string confirmation) =>
        _api.SendAsync(HttpMethod.Post, Dashboard, "/api/tenant/deletion", bearer: tenant.Token, json: new HardDeleteRequest(confirmation), ct: Ct);

    private async Task<HttpResponseMessage> UploadAsync(ProvisionedForTest tenant, string kind, byte[] content)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, new Uri($"http://{Dashboard}/api/tenant/branding/{kind}"));
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tenant.Token);
        request.Content = new ByteArrayContent(content);
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        using var client = _api.CreateClient();
        return await client.SendAsync(request, Ct);
    }

    private async Task<Dictionary<string, string>> ExportAsync(string token)
    {
        using var response = await _api.SendAsync(HttpMethod.Get, Dashboard, "/api/tenant/export", bearer: token, ct: Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Export: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        Assert.Equal("application/zip", response.Content.Headers.ContentType!.MediaType);

        await using var stream = await response.Content.ReadAsStreamAsync(Ct);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            files[entry.FullName] = await reader.ReadToEndAsync(Ct);
        }

        return files;
    }
}
