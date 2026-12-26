using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Slotly.Application.Scheduling;
using Slotly.Domain.Scheduling;
using Slotly.IntegrationTests.Support;

namespace Slotly.IntegrationTests.TenantIsolation;

/// <summary>
/// Layer 4 cases for the scheduling configuration (BR-01). Two businesses are set up alike; signed in as A's
/// OWNER (every permission), every test reaches for B's rows: by id in the route, by id in the body, and by
/// listing. Each must be a 404, never a 403, and must leave B exactly as it was.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class SchedulingIsolationTests(SqlServerDatabaseFixture db, SchedulingIsolationTests.TwoBusinesses two) : IClassFixture<SchedulingIsolationTests.TwoBusinesses>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateOnly Day = new(2027, 5, 5);

    /// <summary>Every route that takes an id, with a body that would succeed on the caller's own row.</summary>
    public static TheoryData<string, string> RoutesWithAnId => new()
    {
        { "GET", "/api/locations/{location}" },
        { "PUT", "/api/locations/{location}" },
        { "PUT", "/api/locations/{location}/hours" },
        { "POST", "/api/locations/{location}/holidays" },
        { "DELETE", "/api/locations/{location}/holidays/{holiday}" },
        { "POST", "/api/locations/{location}/deactivate" },
        { "POST", "/api/locations/{location}/activate" },
        { "GET", "/api/locations/{location}/booking-policy" },
        { "PUT", "/api/locations/{location}/booking-policy" },
        { "DELETE", "/api/locations/{location}/booking-policy" },
        { "PUT", "/api/service-categories/{category}" },
        { "GET", "/api/services/{service}" },
        { "PUT", "/api/services/{service}" },
        { "POST", "/api/services/{service}/deactivate" },
        { "POST", "/api/services/{service}/activate" },
        { "POST", "/api/services/{service}/variants" },
        { "PUT", "/api/services/{service}/variants/{variant}" },
        { "PUT", "/api/services/{service}/resource-types" },
        { "GET", "/api/custom-fields?serviceId={service}" },
        { "PUT", "/api/custom-fields/{field}" },
        { "DELETE", "/api/custom-fields/{field}" },
        { "PUT", "/api/resource-types/{type}" },
        { "PUT", "/api/resources/{resource}" },
        { "GET", "/api/staff/{staff}" },
        { "PUT", "/api/staff/{staff}" },
        { "PUT", "/api/staff/{staff}/services" },
        { "PUT", "/api/staff/{staff}/login" },
        { "GET", "/api/staff/{staff}/future-bookings" },
        { "POST", "/api/staff/{staff}/deactivate" },
        { "POST", "/api/staff/{staff}/activate" },
        { "GET", "/api/staff/{staff}/schedule" },
        { "PUT", "/api/staff/{staff}/schedule" },
        { "POST", "/api/staff/{staff}/schedule/check" },
        { "GET", "/api/staff/{staff}/breaks" },
        { "POST", "/api/staff/{staff}/breaks" },
        { "DELETE", "/api/staff/{staff}/breaks/{break}" },
        { "POST", "/api/staff/{staff}/time-off" },
        { "POST", "/api/time-off/{timeoff}/approve" },
        { "POST", "/api/time-off/{timeoff}/reject" },
        { "DELETE", "/api/time-off/{timeoff}" },
    };

    [Theory]
    [MemberData(nameof(RoutesWithAnId))]
    public async Task Reaching_for_a_row_of_B_as_A_is_a_404_that_changes_nothing(string method, string route)
    {
        var before = await SnapshotOfBAsync();

        using var response = await two.OwnerOfA.SendAsync(new HttpMethod(method), Fill(route, two.B), BodyFor(method, route, two.A));

        Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{method} {route}: expected 404, got {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        Assert.Equal(before, await SnapshotOfBAsync());
    }

    [Fact]
    public async Task Control_the_same_reads_succeed_on_As_own_rows()
    {
        // Without this the 404s above could be passing because nothing works at all.
        foreach (var row in RoutesWithAnId.Where(r => r.Data.Item1 == "GET"))
        {
            using var response = await two.OwnerOfA.SendAsync(HttpMethod.Get, Fill(row.Data.Item2, two.A));
            Assert.True(response.IsSuccessStatusCode, $"{row.Data.Item2}: {(int)response.StatusCode}");
        }
    }

    [Theory]
    [InlineData("/api/locations")]
    [InlineData("/api/service-categories")]
    [InlineData("/api/services")]
    [InlineData("/api/custom-fields")]
    [InlineData("/api/resource-types")]
    [InlineData("/api/resources")]
    [InlineData("/api/staff")]
    [InlineData("/api/time-off")]
    public async Task Lists_as_A_hold_As_rows_and_none_of_Bs(string path)
    {
        using var response = await two.OwnerOfA.SendAsync(HttpMethod.Get, path);
        var body = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(two.A.Values, id => body.Contains(id, StringComparison.Ordinal));
        Assert.DoesNotContain(two.B.Values, id => body.Contains(id, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_id_of_B_in_a_request_body_is_a_404_and_links_nothing()
    {
        var (a, b) = (two.A, two.B);
        (HttpMethod Method, string Path, object Body)[] attempts =
        [
            (HttpMethod.Post, "/api/services", new SaveServiceRequest("Leak", b["category"], DurationMinutes: 30)),
            (HttpMethod.Post, "/api/services", new SaveServiceRequest("Leak", DurationMinutes: 30, LocationIds: [b["location"]])),
            (HttpMethod.Put, $"/api/services/{a["service"]}", new SaveServiceRequest(LocationIds: [a["location"], b["location"]])),
            (HttpMethod.Put, $"/api/services/{a["service"]}/resource-types", new SetRequiredResourcesRequest([new RequiredResourceRequest(b["type"])])),
            (HttpMethod.Post, "/api/custom-fields", new SaveCustomFieldRequest(b["service"], "Leak")),
            (HttpMethod.Post, "/api/resources", new SaveResourceRequest("Leak", b["type"], a["location"])),
            (HttpMethod.Post, "/api/resources", new SaveResourceRequest("Leak", a["type"], b["location"])),
            (HttpMethod.Post, "/api/staff", new SaveStaffRequest("Leak", PrimaryLocationId: b["location"])),
            (HttpMethod.Put, $"/api/staff/{a["staff"]}/services", new SetStaffServicesRequest([new StaffServiceRequest(b["service"])])),
            (HttpMethod.Put, $"/api/staff/{a["staff"]}/services", new SetStaffServicesRequest([new StaffServiceRequest(a["service"], Variants: [new VariantTermsRequest(b["variant"], 30)])])),
            (HttpMethod.Put, $"/api/staff/{a["staff"]}/schedule", new ChangeScheduleRequest(b["location"], null, null, [new WorkingBlockRequest(DayOfWeek.Monday, "09:00", "10:00")])),
            (HttpMethod.Post, $"/api/staff/{a["staff"]}/schedule/check", new ChangeScheduleRequest(b["location"], null, null, [])),
            (HttpMethod.Put, $"/api/staff/{a["staff"]}/login", new LinkLoginRequest(b["user"])),

            // A parent of A's with a child of B's.
            (HttpMethod.Put, $"/api/services/{a["service"]}/variants/{b["variant"]}", new SaveVariantRequest("Leak")),
            (HttpMethod.Delete, $"/api/locations/{a["location"]}/holidays/{b["holiday"]}", new { }),
            (HttpMethod.Delete, $"/api/staff/{a["staff"]}/breaks/{b["break"]}", new { }),
        ];
        var before = await SnapshotOfBAsync();

        foreach (var (method, path, body) in attempts)
        {
            using var response = await two.OwnerOfA.SendAsync(method, path, body);
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{method} {path} {body}: expected 404, got {(int)response.StatusCode}");
        }

        Assert.Equal(before, await SnapshotOfBAsync());
        await using var context = db.CreateContext(two.TenantA);
        Assert.False(await context.Services.AnyAsync(s => s.Name == "Leak", Ct));
        Assert.False(await context.StaffMembers.AnyAsync(s => s.FirstName == "Leak", Ct));
        Assert.False(await context.Resources.AnyAsync(r => r.Name == "Leak", Ct));
    }

    [Fact]
    public async Task The_database_refuses_a_row_that_joins_two_tenants()
    {
        // Below the application: the composite (TenantId, XId) foreign keys, with every application check skipped.
        long locationOfB, staffOfB;
        await using (var asB = db.CreateContext(two.TenantB))
        {
            locationOfB = await asB.Locations.Select(l => l.Id).FirstAsync(Ct);
            staffOfB = await asB.StaffMembers.Select(s => s.Id).FirstAsync(Ct);
        }

        await using (var asA = db.CreateContext(two.TenantA))
        {
            asA.Resources.Add(Resource.Create(await asA.ResourceTypes.Select(t => t.Id).FirstAsync(Ct), locationOfB, "Leak", DateTimeOffset.UtcNow));
            await Assert.ThrowsAsync<DbUpdateException>(() => asA.SaveChangesAsync(Ct));
        }

        await using (var asA = db.CreateContext(two.TenantA))
        {
            asA.StaffBreaks.Add(StaffBreak.OneOff(staffOfB, Day, new(9, 0), new(10, 0), "Leak", DateTimeOffset.UtcNow));
            await Assert.ThrowsAsync<DbUpdateException>(() => asA.SaveChangesAsync(Ct));
        }

        await using (var asA = db.CreateContext(two.TenantA))
        {
            (await asA.TenantUsers.FirstAsync(Ct)).LinkStaffMember(staffOfB);
            await Assert.ThrowsAsync<DbUpdateException>(() => asA.SaveChangesAsync(Ct));
        }
    }

    private static string Fill(string route, IReadOnlyDictionary<string, string> ids) =>
        ids.Aggregate(route, (path, id) => path.Replace("{" + id.Key + "}", id.Value, StringComparison.Ordinal));

    private static object? BodyFor(string method, string route, IReadOnlyDictionary<string, string> own) => (method, route) switch
    {
        ("GET" or "DELETE", _) => null,
        (_, "/api/locations/{location}") => new SaveLocationRequest("Taken over"),
        (_, "/api/locations/{location}/hours") => new SetHoursRequest([]),
        (_, "/api/locations/{location}/holidays") => new AddHolidayRequest(Day, "Taken over"),
        (_, "/api/locations/{location}/booking-policy") => new SavePolicyRequest(MinLeadTimeMinutes: 5),
        (_, "/api/service-categories/{category}") => new SaveCategoryRequest("Taken over"),
        (_, "/api/services/{service}") => new SaveServiceRequest("Taken over"),
        (_, "/api/services/{service}/variants") => new SaveVariantRequest("Taken over", 30, 1),
        (_, "/api/services/{service}/variants/{variant}") => new SaveVariantRequest("Taken over"),
        (_, "/api/services/{service}/resource-types") => new SetRequiredResourcesRequest([]),
        (_, "/api/custom-fields/{field}") => new SaveCustomFieldRequest(Label: "Taken over"),
        (_, "/api/resource-types/{type}") => new SaveResourceTypeRequest("Taken over"),
        (_, "/api/resources/{resource}") => new SaveResourceRequest("Taken over"),
        (_, "/api/staff/{staff}") => new SaveStaffRequest("Taken over"),
        (_, "/api/staff/{staff}/services") => new SetStaffServicesRequest([]),
        (_, "/api/staff/{staff}/login") => new LinkLoginRequest(null),
        (_, "/api/staff/{staff}/schedule" or "/api/staff/{staff}/schedule/check") => new ChangeScheduleRequest(own["location"], null, null, []),
        (_, "/api/staff/{staff}/breaks") => new AddBreakRequest("Taken over", "09:00", "10:00", Date: Day),
        (_, "/api/staff/{staff}/time-off") => new AddTimeOffRequest(Day),
        _ => new { },
    };

    /// <summary>Everything B has in the scheduling tables, as text: any change at all shows.</summary>
    private async Task<string> SnapshotOfBAsync()
    {
        await using var asB = db.CreateContext(two.TenantB);
        return JsonSerializer.Serialize(new object[]
        {
            await asB.Locations.AsNoTracking().Include(l => l.Hours).Include(l => l.Holidays).ToListAsync(Ct),
            await asB.ServiceCategories.AsNoTracking().ToListAsync(Ct),
            await asB.Services.AsNoTracking().Include(s => s.Locations).Include(s => s.Variants).Include(s => s.ResourceTypes).AsSplitQuery().ToListAsync(Ct),
            await asB.CustomFields.AsNoTracking().ToListAsync(Ct),
            await asB.ResourceTypes.AsNoTracking().ToListAsync(Ct),
            await asB.Resources.AsNoTracking().ToListAsync(Ct),
            await asB.StaffMembers.AsNoTracking().Include(s => s.Services).Include(s => s.Schedules).AsSplitQuery().ToListAsync(Ct),
            await asB.StaffBreaks.AsNoTracking().ToListAsync(Ct),
            await asB.StaffTimeOff.AsNoTracking().ToListAsync(Ct),
            await asB.BookingPolicies.AsNoTracking().ToListAsync(Ct),
            await asB.TenantUsers.AsNoTracking().Select(u => new { u.PublicId, u.StaffMemberId }).ToListAsync(Ct),
        });
    }

    /// <summary>Two businesses set up through the API with the same names, so a leak cannot hide behind different-looking rows.</summary>
    public sealed class TwoBusinesses(SqlServerDatabaseFixture db) : IAsyncLifetime
    {
        private readonly SlotlyApiFactory _api = new(db);

        public long TenantA { get; private set; }
        public long TenantB { get; private set; }
        public SchedulingClient OwnerOfA { get; private set; } = null!;
        public IReadOnlyDictionary<string, string> A { get; private set; } = null!;
        public IReadOnlyDictionary<string, string> B { get; private set; } = null!;

        public async ValueTask InitializeAsync()
        {
            (TenantA, OwnerOfA, A) = await SetUpAsync();
            (TenantB, _, B) = await SetUpAsync();
        }

        public ValueTask DisposeAsync() => _api.DisposeAsync();

        private async Task<(long, SchedulingClient, IReadOnlyDictionary<string, string>)> SetUpAsync()
        {
            var tenant = await _api.SignupAsync(SignupClient.Request(slug: SignupClient.UniqueSlug("twin"), businessName: "Twin Salon"), Ct);
            var owner = new SchedulingClient(_api, tenant.Token);
            var location = (await owner.OnlyLocationAsync()).Id;
            var staff = (await owner.OnlyStaffAsync()).Id;
            var category = (await owner.PostAsync<CategoryView>("/api/service-categories", new SaveCategoryRequest("Lasers"))).Id;
            var service = await owner.PostAsync<ServiceView>("/api/services", new SaveServiceRequest("Laser", category, DurationMinutes: 45, Price: 100));
            var type = (await owner.PostAsync<ResourceTypeView>("/api/resource-types", new SaveResourceTypeRequest("Laser machine"))).Id;
            await owner.PutAsync<ServiceView>($"/api/services/{service.Id}/resource-types", new SetRequiredResourcesRequest([new RequiredResourceRequest(type)]));
            await owner.PutAsync<PolicyView>($"/api/locations/{location}/booking-policy", new SavePolicyRequest(MinLeadTimeMinutes: 90));

            string user;
            await using (var context = db.CreateContext(tenant.TenantId))
            {
                user = await context.TenantUsers.Select(u => u.PublicId).SingleAsync(Ct);
            }

            var ids = new Dictionary<string, string>
            {
                ["location"] = location,
                ["staff"] = staff,
                ["user"] = user,
                ["category"] = category,
                ["service"] = service.Id,
                ["type"] = type,
                ["variant"] = (await owner.PostAsync<ServiceView>($"/api/services/{service.Id}/variants", new SaveVariantRequest("Long", 60, 200))).Variants[0].Id,
                ["holiday"] = (await owner.PostAsync<HolidayView>($"/api/locations/{location}/holidays", new AddHolidayRequest(Day.AddDays(1), "Closed"))).Id,
                ["resource"] = (await owner.PostAsync<ResourceView>("/api/resources", new SaveResourceRequest("Laser 1", type, location))).Id,
                ["field"] = (await owner.PostAsync<CustomFieldView>("/api/custom-fields", new SaveCustomFieldRequest(service.Id, "Skin type"))).Id,
                ["break"] = (await owner.PostAsync<List<BreakView>>($"/api/staff/{staff}/breaks", new AddBreakRequest("Lunch", "13:00", "14:00", [DayOfWeek.Monday])))[0].Id,
                ["timeoff"] = (await owner.PostAsync<TimeOffView>($"/api/staff/{staff}/time-off", new AddTimeOffRequest(Day))).Id,
            };
            return (tenant.TenantId, owner, ids);
        }
    }
}
