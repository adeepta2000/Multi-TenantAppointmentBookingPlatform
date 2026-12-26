using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Slotly.Application.Bookings;
using Slotly.Application.Scheduling;
using Slotly.Domain.Common;
using Slotly.Domain.Identity;
using Slotly.Domain.Scheduling;
using Slotly.IntegrationTests.Support;

namespace Slotly.IntegrationTests.Scheduling;

/// <summary>
/// Staff, effective-dated schedules, breaks, time off and deactivation (BR-14) over the real API and SQL
/// Server. The bookings a change runs into come from a test double of the module contract,
/// <see cref="IStaffBookingReader"/>, which can hold any booking a test needs; everything else is production code.
/// The real reader is covered by BookingLifecycleTests.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class StaffSchedulingTests(SqlServerDatabaseFixture db, StaffSchedulingTests.ApiWithBookings fixture) : IClassFixture<StaffSchedulingTests.ApiWithBookings>
{
    private readonly SlotlyApiFactory _api = fixture.Api;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly TodayInDhaka => IanaTimeZone.LocalDate("Asia/Dhaka", DateTimeOffset.UtcNow);

    private async Task<(SchedulingClient Owner, ProvisionedForTest Tenant)> NewBusinessAsync()
    {
        var tenant = await _api.SignupAsync(SignupClient.Request(slug: SignupClient.UniqueSlug("staff")), Ct);
        return (new SchedulingClient(_api, tenant.Token), tenant);
    }

    private async Task<SchedulingClient> SignInStaffAsync(ProvisionedForTest tenant, string? linkedTo)
    {
        var email = $"stylist-{Guid.NewGuid():N}@example.test";
        long? staffId = null;
        if (linkedTo is not null)
        {
            await using var context = db.CreateContext(tenant.TenantId);
            staffId = await context.StaffMembers.Where(s => s.PublicId == linkedTo).Select(s => s.Id).SingleAsync(Ct);
        }

        await db.CreateTenantUserAsync(tenant.TenantId, email, "a-long-stylist-passphrase", SystemRoles.Staff, staffMemberId: staffId);
        return new SchedulingClient(_api, (await _api.LoginAsync(tenant.Slug, email, "a-long-stylist-passphrase", Ct)).AccessToken);
    }

    // ---- Effective dating ------------------------------------------------------------------------

    [Fact]
    public async Task Changing_a_schedule_does_not_alter_how_a_past_date_resolves()
    {
        var (owner, tenant) = await NewBusinessAsync();
        var location = await owner.OnlyLocationAsync();
        var staff = await owner.OnlyStaffAsync();
        var today = TodayInDhaka;
        var lastMonth = today.AddDays(-30);

        // Signup starts the schedule today; give the business two months of history.
        await using (var context = db.CreateContext(tenant.TenantId))
        {
            await context.StaffSchedules.ExecuteUpdateAsync(s => s.SetProperty(x => x.EffectiveFrom, today.AddDays(-60)), Ct);
        }

        var before = await PatternOnAsync(owner, staff.Id, lastMonth);
        Assert.Equal(6, before.Count);
        Assert.All(before, b => Assert.Equal(("10:00", "20:00"), (b.Start, b.End)));

        await owner.PutAsync<List<WorkingBlockView>>($"/api/staff/{staff.Id}/schedule",
            new ChangeScheduleRequest(location.Id, null, null, [new WorkingBlockRequest(DayOfWeek.Monday, "14:00", "22:00")]));

        // Last month still renders as it did; the old pattern has only gained the date it ended.
        var replaced = before.Select(b => b with { EffectiveTo = today.AddDays(-1) }).ToList();
        Assert.Equal(replaced, await PatternOnAsync(owner, staff.Id, lastMonth));
        Assert.Equal(replaced, await PatternOnAsync(owner, staff.Id, today.AddDays(-1)));
        Assert.Equal([(DayOfWeek.Monday, "14:00", "22:00")], (await PatternOnAsync(owner, staff.Id, today)).Select(b => (b.Day, b.Start, b.End)));

        // The same through the domain resolution the availability engine will use, from rows as SQL Server stored them.
        await using (var context = db.CreateContext(tenant.TenantId))
        {
            var row = await context.StaffMembers.Include(s => s.Schedules).SingleAsync(Ct);
            var locationKey = await context.Locations.Select(l => l.Id).SingleAsync(Ct);
            var pastMonday = Enumerable.Range(1, 7).Select(i => today.AddDays(-i)).Single(d => d.DayOfWeek == DayOfWeek.Monday);
            var comingMonday = Enumerable.Range(0, 7).Select(i => today.AddDays(i)).Single(d => d.DayOfWeek == DayOfWeek.Monday);
            Assert.Equal([new LocalTimeRange(new(10, 0), new(20, 0))], row.WorkingHoursOn(pastMonday, locationKey));
            Assert.Equal([new LocalTimeRange(new(14, 0), new(22, 0))], row.WorkingHoursOn(comingMonday, locationKey));
        }

        Assert.Equal((400, "schedule.effective_from_past"), await owner.RefusedAsync(HttpMethod.Put, $"/api/staff/{staff.Id}/schedule",
            new ChangeScheduleRequest(location.Id, today.AddDays(-1), null, [])));
    }

    [Fact]
    public async Task Two_people_changing_one_schedule_at_once_cannot_both_win()
    {
        var (owner, tenant) = await NewBusinessAsync();
        var location = await owner.OnlyLocationAsync();
        var stylist = await owner.PostAsync<StaffView>("/api/staff", new SaveStaffRequest("Rima")); // no schedule yet: only inserts, no shared row
        var bodies = Enumerable.Range(8, 6).Select(h =>
            new ChangeScheduleRequest(location.Id, null, null, [new WorkingBlockRequest(DayOfWeek.Monday, $"{h:00}:00", "20:00")]));

        var responses = await Task.WhenAll(bodies.Select(b => owner.SendAsync(HttpMethod.Put, $"/api/staff/{stylist.Id}/schedule", b)));

        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(await PatternOnAsync(owner, stylist.Id, TodayInDhaka)); // never two overlapping patterns
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    // ---- Staff, services, login ------------------------------------------------------------------

    [Fact]
    public async Task A_stylist_is_bookable_without_a_login_and_a_senior_has_her_own_terms()
    {
        var (owner, tenant) = await NewBusinessAsync();
        var location = await owner.OnlyLocationAsync();
        var services = await owner.GetAsync<List<ServiceView>>("/api/services");
        var haircut = (await owner.PostAsync<ServiceView>($"/api/services/{services[0].Id}/variants", new SaveVariantRequest("Long", 60, 5000)));
        var variant = Assert.Single(haircut.Variants);
        var stylist = await owner.PostAsync<StaffView>("/api/staff", new SaveStaffRequest("Rima", "Akter", Bio: "Colour specialist", PrimaryLocationId: location.Id));
        Assert.False(stylist.HasLogin);
        Assert.True(stylist.IsActive && stylist.IsBookableOnline);

        var saved = await owner.PutAsync<StaffView>($"/api/staff/{stylist.Id}/services", new SetStaffServicesRequest(
        [
            new StaffServiceRequest(haircut.Id, Variants: [new VariantTermsRequest(variant.Id, 75, 6500)]),
            new StaffServiceRequest(services[1].Id, DurationMinutes: 90, Price: 9000),
        ]));

        Assert.Equal((75, 6500m), saved.Services.Single(s => s.ServiceId == haircut.Id).Variants.Select(v => (v.DurationMinutes!.Value, v.Price!.Value)).Single());
        Assert.Equal((90, 9000m), saved.Services.Where(s => s.ServiceId == services[1].Id).Select(s => (s.DurationMinutes!.Value, s.Price!.Value)).Single());

        // A variant of one service means nothing on another.
        Assert.Equal(404, (await owner.RefusedAsync(HttpMethod.Put, $"/api/staff/{stylist.Id}/services",
            new SetStaffServicesRequest([new StaffServiceRequest(services[1].Id, Variants: [new VariantTermsRequest(variant.Id, 75)])]))).Status);

        // Replacing the list removes what is no longer in it.
        saved = await owner.PutAsync<StaffView>($"/api/staff/{stylist.Id}/services", new SetStaffServicesRequest([new StaffServiceRequest(services[1].Id)]));
        Assert.Null(Assert.Single(saved.Services).DurationMinutes);

        await owner.PutAsync<List<WorkingBlockView>>($"/api/staff/{stylist.Id}/schedule",
            new ChangeScheduleRequest(location.Id, null, null, [new WorkingBlockRequest(DayOfWeek.Monday, "10:00", "18:00")]));
        Assert.Contains((await _api.BookingPageAsync(tenant.Host, Ct)).Staff, s => s.Id == stylist.Id);

        // Once her schedule there has run out, the booking page no longer offers her.
        await using (var context = db.CreateContext(tenant.TenantId))
        {
            await context.StaffSchedules.Where(s => context.StaffMembers.Any(m => m.Id == s.StaffMemberId && m.PublicId == stylist.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.EffectiveFrom, TodayInDhaka.AddDays(-9)).SetProperty(x => x.EffectiveTo, TodayInDhaka.AddDays(-2)), Ct);
        }

        Assert.DoesNotContain((await _api.BookingPageAsync(tenant.Host, Ct)).Staff, s => s.Id == stylist.Id);
    }

    [Fact]
    public async Task A_login_can_be_linked_and_unlinked_but_never_silently_moved()
    {
        var (owner, tenant) = await NewBusinessAsync();
        var first = await owner.PostAsync<StaffView>("/api/staff", new SaveStaffRequest("Rima"));
        var second = await owner.PostAsync<StaffView>("/api/staff", new SaveStaffRequest("Sadia"));
        var user = await db.CreateTenantUserAsync(tenant.TenantId, $"rima-{Guid.NewGuid():N}@example.test", "a-long-stylist-passphrase", SystemRoles.Staff);

        Assert.True((await owner.PutAsync<StaffView>($"/api/staff/{first.Id}/login", new LinkLoginRequest(user.PublicId))).HasLogin);
        Assert.Equal((409, "staff.user_linked"), await owner.RefusedAsync(HttpMethod.Put, $"/api/staff/{second.Id}/login", new LinkLoginRequest(user.PublicId)));

        var signedIn = new SchedulingClient(_api, (await _api.LoginAsync(tenant.Slug, user.Email, user.Password, Ct)).AccessToken);
        Assert.Equal(first.Id, (await signedIn.OnlyStaffAsync()).Id); // FR-9.6: only herself

        Assert.False((await owner.PutAsync<StaffView>($"/api/staff/{first.Id}/login", new LinkLoginRequest(null))).HasLogin);
        Assert.Empty(await signedIn.GetAsync<List<StaffView>>("/api/staff")); // at once, not when a cache expires
    }

    [Fact]
    public async Task The_staff_role_sees_only_itself_and_changes_nothing()
    {
        var (owner, tenant) = await NewBusinessAsync();
        var nadia = await owner.OnlyStaffAsync();
        var rima = await owner.PostAsync<StaffView>("/api/staff", new SaveStaffRequest("Rima"));
        var asRima = await SignInStaffAsync(tenant, rima.Id);

        Assert.Equal(rima.Id, (await asRima.OnlyStaffAsync()).Id);
        Assert.Equal(404, (await asRima.RefusedAsync(HttpMethod.Get, $"/api/staff/{nadia.Id}/schedule")).Status);
        Assert.Equal(404, (await asRima.RefusedAsync(HttpMethod.Get, $"/api/staff/{nadia.Id}/breaks")).Status);
        Assert.Equal((403, "permission.missing"), await asRima.RefusedAsync(HttpMethod.Put, $"/api/staff/{rima.Id}", new SaveStaffRequest("Boss")));
        Assert.Equal((403, "permission.missing"), await asRima.RefusedAsync(HttpMethod.Post, "/api/services", new SaveServiceRequest("Free")));
        Assert.Equal((403, "permission.missing"), await asRima.RefusedAsync(HttpMethod.Post, "/api/locations", new SaveLocationRequest("Mine")));
        Assert.Empty(await (await SignInStaffAsync(tenant, linkedTo: null)).GetAsync<List<StaffView>>("/api/staff"));
    }

    // ---- Breaks and time off ---------------------------------------------------------------------

    [Fact]
    public async Task Breaks_repeat_on_weekdays_or_happen_once()
    {
        var (owner, _) = await NewBusinessAsync();
        var staff = await owner.OnlyStaffAsync();
        var path = $"/api/staff/{staff.Id}/breaks";

        var lunch = await owner.PostAsync<List<BreakView>>(path, new AddBreakRequest("Lunch", "13:00", "13:45", Enum.GetValues<DayOfWeek>()));
        await owner.PostAsync<List<BreakView>>(path, new AddBreakRequest("Friday prayer", "13:00", "14:00", [DayOfWeek.Friday]));
        var once = await owner.PostAsync<List<BreakView>>(path, new AddBreakRequest("Dentist", "09:00", "10:00", Date: new DateOnly(2027, 3, 2)));

        Assert.Equal(7, lunch.Count);
        Assert.Equal((false, (DayOfWeek?)null, new DateOnly(2027, 3, 2)), (once[0].IsRecurring, once[0].Day, once[0].Date!.Value));
        Assert.Equal((400, "break.when"), await owner.RefusedAsync(HttpMethod.Post, path, new AddBreakRequest("Both", "09:00", "10:00", [DayOfWeek.Friday], new DateOnly(2027, 3, 2))));

        using var removed = await owner.SendAsync(HttpMethod.Delete, $"{path}/{lunch[0].Id}");
        Assert.True(removed.IsSuccessStatusCode);
        Assert.Equal(8, (await owner.GetAsync<List<BreakView>>(path)).Count);
    }

    [Fact]
    public async Task Time_off_asked_for_by_staff_waits_for_approval_unless_the_business_switched_that_off()
    {
        var (owner, tenant) = await NewBusinessAsync();
        var nadia = await owner.OnlyStaffAsync();
        var rima = await owner.PostAsync<StaffView>("/api/staff", new SaveStaffRequest("Rima"));
        var asRima = await SignInStaffAsync(tenant, rima.Id);
        var day = new DateOnly(2027, 3, 1);

        // A manager's entry needs no approval. Rima cannot see it, or ask on Nadia's behalf.
        var entered = await owner.PostAsync<TimeOffView>($"/api/staff/{nadia.Id}/time-off", new AddTimeOffRequest(day, day.AddDays(4), Reason: "Holiday"));
        Assert.Equal((TimeOffStatus.Approved, true, day, day.AddDays(4)), (entered.Status, entered.IsAllDay, entered.StartDate, entered.EndDate));
        Assert.Equal(404, (await asRima.RefusedAsync(HttpMethod.Post, $"/api/staff/{nadia.Id}/time-off", new AddTimeOffRequest(day))).Status);

        var asked = await asRima.PostAsync<TimeOffView>($"/api/staff/{rima.Id}/time-off", new AddTimeOffRequest(day, null, "13:00", "17:30", "Exam"));
        Assert.Equal((TimeOffStatus.Requested, "13:00", "17:30", "Exam"), (asked.Status, asked.StartTime, asked.EndTime, asked.Reason));
        Assert.Equal(asked, Assert.Single(await asRima.GetAsync<List<TimeOffView>>("/api/time-off")));
        Assert.Equal((403, "permission.missing"), await asRima.RefusedAsync(HttpMethod.Post, $"/api/time-off/{asked.Id}/approve", new DecideTimeOffRequest()));
        Assert.Equal(asked.Id, Assert.Single(await owner.GetAsync<List<TimeOffView>>($"/api/time-off?status={(int)TimeOffStatus.Requested}")).Id);

        var approved = await owner.PostAsync<TimeOffView>($"/api/time-off/{asked.Id}/approve", new DecideTimeOffRequest("Good luck"));
        Assert.Equal((TimeOffStatus.Approved, "Good luck"), (approved.Status, approved.Notes));
        Assert.Equal((409, "time_off.already_decided"), await owner.RefusedAsync(HttpMethod.Post, $"/api/time-off/{asked.Id}/reject", new DecideTimeOffRequest()));
        Assert.Equal((409, "time_off.already_decided"), await asRima.RefusedAsync(HttpMethod.Delete, $"/api/time-off/{asked.Id}"));

        await using (var context = db.CreateContext(tenant.TenantId))
        {
            // Stored and read back as the wall-clock time that was typed: no UTC marker, no shift.
            var row = await context.StaffTimeOff.SingleAsync(t => t.PublicId == asked.Id, Ct);
            Assert.Equal(new DateTime(2027, 3, 1, 13, 0, 0), row.StartDateTimeLocal);
            Assert.Equal(DateTimeKind.Unspecified, row.StartDateTimeLocal.Kind);
            Assert.Equal(await context.TenantUsers.Where(u => u.IsOwner).Select(u => u.Id).SingleAsync(Ct), row.ApprovedById);
        }

        await owner.PutAsync<TimeOffSettings>("/api/time-off/settings", new TimeOffSettings(RequiresApproval: false));
        var direct = await asRima.PostAsync<TimeOffView>($"/api/staff/{rima.Id}/time-off", new AddTimeOffRequest(day.AddDays(7)));
        Assert.Equal(TimeOffStatus.Approved, direct.Status);
    }

    // ---- BR-14 -----------------------------------------------------------------------------------

    [Fact]
    public async Task Deactivating_staff_with_future_bookings_lists_every_one_and_changes_nothing()
    {
        var (owner, tenant) = await NewBusinessAsync();
        var stylist = await owner.PostAsync<StaffView>("/api/staff", new SaveStaffRequest("Rima"));
        long staffKey;
        await using (var context = db.CreateContext(tenant.TenantId))
        {
            staffKey = await context.StaffMembers.Where(s => s.PublicId == stylist.Id).Select(s => s.Id).SingleAsync(Ct);
        }

        var tomorrow = DateTime.UtcNow.Date.AddDays(1).AddHours(4);
        var booked = new[] { Booking("NAD-0002", tomorrow.AddDays(3)), Booking("NAD-0001", tomorrow), Booking("NAD-PAST", tomorrow.AddDays(-9)) };
        fixture.Bookings.Set(staffKey, booked);

        using var refused = await owner.SendAsync(HttpMethod.Post, $"/api/staff/{stylist.Id}/deactivate");

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("staff.future_bookings", problem.GetProperty("code").GetString());
        Assert.Contains("Rima still has 2 future bookings", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(["NAD-0001", "NAD-0002"], problem.GetProperty("bookings").EnumerateArray().Select(b => b.GetProperty("reference").GetString()!));
        Assert.True((await owner.GetAsync<StaffView>($"/api/staff/{stylist.Id}")).IsActive);
        Assert.Equal(["NAD-0001", "NAD-0002"], (await owner.GetAsync<List<AffectedBooking>>($"/api/staff/{stylist.Id}/future-bookings")).Select(b => b.Reference));

        // One reassigned: the other still blocks. Both gone: it goes through.
        fixture.Bookings.Set(staffKey, booked[0], booked[2]);
        Assert.Equal((409, "staff.future_bookings"), await owner.RefusedAsync(HttpMethod.Post, $"/api/staff/{stylist.Id}/deactivate"));
        fixture.Bookings.Set(staffKey, booked[2]);
        using var done = await owner.SendAsync(HttpMethod.Post, $"/api/staff/{stylist.Id}/deactivate");
        Assert.Equal(HttpStatusCode.NoContent, done.StatusCode);

        // Deactivated, not deleted: the row and the past booking are still there, and it can be undone.
        Assert.False((await owner.GetAsync<StaffView>($"/api/staff/{stylist.Id}")).IsActive);
        Assert.Equal(booked[2], Assert.Single(fixture.Bookings.Of(staffKey)));
        Assert.True((await owner.PostAsync<StaffView>($"/api/staff/{stylist.Id}/activate", new { })).IsActive);
    }

    // ---- Bookings outside new hours (§4.5) ---------------------------------------------------------

    [Fact]
    public async Task A_schedule_change_that_strands_bookings_lists_every_one_and_waits_for_them_to_be_acknowledged()
    {
        var (owner, tenant) = await NewBusinessAsync();
        var location = await owner.OnlyLocationAsync();
        var staff = await owner.OnlyStaffAsync(); // Monday to Saturday, 10:00 to 20:00
        long staffKey;
        await using (var context = db.CreateContext(tenant.TenantId))
        {
            staffKey = await context.StaffMembers.Select(s => s.Id).SingleAsync(Ct);
        }

        var from = TodayInDhaka.AddDays(7);
        var thursday = Enumerable.Range(0, 7).Select(i => from.AddDays(i)).Single(d => d.DayOfWeek == DayOfWeek.Thursday);
        var fits = LocalBooking("FITS", location.Id, thursday, "15:15"); // ends 16:00, buffer to 16:15
        var buffer = LocalBooking("BUFFER", location.Id, thursday, "16:10"); // ends 16:55, but its buffer runs to 17:10
        var late = LocalBooking("LATE", location.Id, thursday.AddDays(7), "18:00");
        var before = LocalBooking("BEFORE", location.Id, thursday.AddDays(-7), "18:00"); // ahead of the change
        var elsewhere = LocalBooking("ELSEWHERE", "01ANOTHERLOCATION000000000", thursday, "18:00");
        fixture.Bookings.Set(staffKey, late, buffer, fits, before, elsewhere);

        var change = new ChangeScheduleRequest(location.Id, from, null, [new WorkingBlockRequest(DayOfWeek.Thursday, "10:00", "13:00"), new WorkingBlockRequest(DayOfWeek.Thursday, "13:00", "17:00")]);
        var path = $"/api/staff/{staff.Id}/schedule";
        var untouched = await owner.GetAsync<List<WorkingBlockView>>(path);

        // The check lists them and changes nothing.
        Assert.Equal(["BUFFER", "LATE"], (await owner.PostAsync<List<AffectedBooking>>($"{path}/check", change)).Select(b => b.Reference));
        Assert.Equal(untouched, await owner.GetAsync<List<WorkingBlockView>>(path));

        // Saving without having seen them is refused, and so is saving with only some of them seen.
        using var refused = await owner.SendAsync(HttpMethod.Put, path, change);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("schedule.bookings_outside", problem.GetProperty("code").GetString());
        Assert.Equal(["BUFFER", "LATE"], problem.GetProperty("bookings").EnumerateArray().Select(b => b.GetProperty("reference").GetString()!));
        Assert.Equal((409, "schedule.bookings_outside"), await owner.RefusedAsync(HttpMethod.Put, path, change with { AcknowledgedBookingIds = ["LATE"] }));
        Assert.Equal(untouched, await owner.GetAsync<List<WorkingBlockView>>(path));

        // A temporary change only concerns bookings up to its last day.
        Assert.Equal(["BUFFER"], (await owner.PostAsync<List<AffectedBooking>>($"{path}/check", change with { EffectiveTo = thursday })).Select(b => b.Reference));

        // Acknowledged, it saves. The bookings are still there.
        await owner.PutAsync<List<WorkingBlockView>>(path, change with { AcknowledgedBookingIds = ["LATE", "BUFFER"] });
        Assert.Equal(["10:00", "13:00"], (await PatternOnAsync(owner, staff.Id, thursday)).Select(b => b.Start));
        Assert.Equal(5, fixture.Bookings.Of(staffKey).Length);
    }

    private static AffectedBooking Booking(string reference, DateTime startUtc, string locationId = "01LOCATION") =>
        new(reference, reference, "Haircut", locationId, startUtc, startUtc.AddMinutes(45), startUtc, startUtc.AddMinutes(60),
            DateTime.SpecifyKind(startUtc.AddHours(6), DateTimeKind.Unspecified), "Asia/Dhaka");

    /// <summary>45 minutes and a 15-minute buffer after, at a wall-clock time in Dhaka (UTC+6 all year).</summary>
    private static AffectedBooking LocalBooking(string reference, string locationId, DateOnly date, string time) =>
        Booking(reference, date.ToDateTime(TimeOnly.Parse(time, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc).AddHours(-6), locationId);

    private static Task<List<WorkingBlockView>> PatternOnAsync(SchedulingClient client, string staffId, DateOnly date) =>
        client.GetAsync<List<WorkingBlockView>>($"/api/staff/{staffId}/schedule?on={date:yyyy-MM-dd}");

    /// <summary>The API with a booking list the tests control, honouring the contract (still to come, earliest first).</summary>
    public sealed class ApiWithBookings : IAsyncDisposable
    {
        public ApiWithBookings(SqlServerDatabaseFixture db) =>
            Api = new SlotlyApiFactory(db, services: s => s.AddSingleton<IStaffBookingReader>(Bookings));

        public FakeBookings Bookings { get; } = new();

        public SlotlyApiFactory Api { get; }

        public ValueTask DisposeAsync() => Api.DisposeAsync();
    }

    public sealed class FakeBookings : IStaffBookingReader
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<long, AffectedBooking[]> _bookings = new();

        public void Set(long staffMemberId, params AffectedBooking[] bookings) => _bookings[staffMemberId] = bookings;

        public AffectedBooking[] Of(long staffMemberId) => _bookings.GetValueOrDefault(staffMemberId, []);

        public Task<IReadOnlyList<AffectedBooking>> ListUpcomingAsync(long staffMemberId, DateTime nowUtc, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AffectedBooking>>(Of(staffMemberId).Where(b => b.EndUtc > nowUtc).OrderBy(b => b.StartUtc).ToList());
    }
}
