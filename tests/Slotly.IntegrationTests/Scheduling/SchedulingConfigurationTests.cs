using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Slotly.Application.Scheduling;
using Slotly.Domain.Scheduling;
using Slotly.IntegrationTests.Support;

namespace Slotly.IntegrationTests.Scheduling;

/// <summary>Locations, holidays, services, resources, policies and intake fields over the real API and SQL Server.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class SchedulingConfigurationTests(SqlServerDatabaseFixture db, SlotlyApiFixture fixture) : IClassFixture<SlotlyApiFixture>
{
    private static readonly DateOnly VictoryDay = new(2027, 12, 16);

    private readonly SlotlyApiFactory _api = fixture.Api;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(SchedulingClient Owner, ProvisionedForTest Tenant)> NewBusinessAsync()
    {
        var tenant = await _api.SignupAsync(SignupClient.Request(slug: SignupClient.UniqueSlug("sched")), Ct);
        return (new SchedulingClient(_api, tenant.Token), tenant);
    }

    [Fact]
    public async Task A_holiday_applies_to_one_location_and_not_to_another_in_another_time_zone()
    {
        var (owner, tenant) = await NewBusinessAsync();
        var dhaka = await owner.OnlyLocationAsync();
        var london = await owner.PostAsync<LocationView>("/api/locations", new SaveLocationRequest("London studio", "Europe/London", City: "London"));
        Assert.All(london.Hours, h => Assert.True(h.IsClosed)); // closed until its hours are set
        await owner.PutAsync<LocationView>($"/api/locations/{london.Id}/hours",
            new SetHoursRequest([new OpeningHoursRequest(VictoryDay.DayOfWeek, "09:00", "17:30")]));

        var holiday = await owner.PostAsync<HolidayView>($"/api/locations/{dhaka.Id}/holidays", new AddHolidayRequest(VictoryDay, "Victory Day"));
        Assert.True(holiday.IsFullDay);

        await using (var context = db.CreateContext(tenant.TenantId))
        {
            var stored = await context.Locations.Include(l => l.Hours).Include(l => l.Holidays).ToDictionaryAsync(l => l.PublicId, Ct);
            Assert.Equal("Asia/Dhaka", stored[dhaka.Id].TimeZoneId);
            Assert.Equal("Europe/London", stored[london.Id].TimeZoneId); // differs from the tenant's
            Assert.Empty(stored[dhaka.Id].OpeningHoursOn(VictoryDay));
            Assert.Equal([new LocalTimeRange(new(9, 0), new(17, 30))], stored[london.Id].OpeningHoursOn(VictoryDay)); // stored exactly as typed
        }

        // A partial closure at the other location, then the first one lifted.
        await owner.PostAsync<HolidayView>($"/api/locations/{london.Id}/holidays", new AddHolidayRequest(VictoryDay, "Staff lunch", "12:00", "14:00"));
        using var removed = await owner.SendAsync(HttpMethod.Delete, $"/api/locations/{dhaka.Id}/holidays/{holiday.Id}");
        Assert.True(removed.IsSuccessStatusCode);

        await using (var context = db.CreateContext(tenant.TenantId))
        {
            var stored = await context.Locations.Include(l => l.Hours).Include(l => l.Holidays).ToDictionaryAsync(l => l.PublicId, Ct);
            Assert.NotEmpty(stored[dhaka.Id].OpeningHoursOn(VictoryDay));
            Assert.Equal(
                [new LocalTimeRange(new(9, 0), new(12, 0)), new LocalTimeRange(new(14, 0), new(17, 30))],
                stored[london.Id].OpeningHoursOn(VictoryDay));
        }
    }

    [Fact]
    public async Task Hours_are_edited_in_place_and_an_offset_is_refused()
    {
        var (owner, tenant) = await NewBusinessAsync();
        var location = await owner.OnlyLocationAsync();

        var changed = await owner.PutAsync<LocationView>($"/api/locations/{location.Id}/hours",
            new SetHoursRequest([new OpeningHoursRequest(DayOfWeek.Monday, "08:15", "16:45")]));

        Assert.Equal(("08:15", "16:45"), (changed.Hours.Single(h => h.Day == DayOfWeek.Monday).Open, changed.Hours.Single(h => h.Day == DayOfWeek.Monday).Close));
        Assert.Equal(6, changed.Hours.Count(h => h.IsClosed));
        await using var context = db.CreateContext(tenant.TenantId);
        Assert.Equal(7, await context.BusinessHours.CountAsync(Ct));

        Assert.Equal((400, "location.hours_format"), await owner.RefusedAsync(HttpMethod.Put, $"/api/locations/{location.Id}/hours",
            new SetHoursRequest([new OpeningHoursRequest(DayOfWeek.Monday, "08:15Z", "16:45Z")])));
        Assert.Equal((400, "timezone.not_iana"), await owner.RefusedAsync(HttpMethod.Post, "/api/locations", new SaveLocationRequest("X", "+06:00")));
    }

    [Fact]
    public async Task A_service_requires_two_resource_types()
    {
        var (owner, tenant) = await NewBusinessAsync();
        var location = await owner.OnlyLocationAsync();
        var room = await owner.PostAsync<ResourceTypeView>("/api/resource-types", new SaveResourceTypeRequest("Treatment room"));
        var laser = await owner.PostAsync<ResourceTypeView>("/api/resource-types", new SaveResourceTypeRequest("Laser machine"));
        await owner.PostAsync<ResourceView>("/api/resources", new SaveResourceRequest("Room 1", room.Id, location.Id));
        await owner.PostAsync<ResourceView>("/api/resources", new SaveResourceRequest("Laser", laser.Id, location.Id));
        var service = await owner.PostAsync<ServiceView>("/api/services",
            new SaveServiceRequest("Laser hair removal", DurationMinutes: 45, BufferAfterMinutes: 15, Price: 5000));
        Assert.Equal([location.Id], service.LocationIds); // offered everywhere unless told otherwise
        Assert.Equal(60, service.TotalBlockMinutes);

        var updated = await owner.PutAsync<ServiceView>($"/api/services/{service.Id}/resource-types",
            new SetRequiredResourcesRequest([new RequiredResourceRequest(room.Id), new RequiredResourceRequest(laser.Id)]));

        Assert.Equal([("Laser machine", 1), ("Treatment room", 1)], updated.ResourceTypes.Select(r => (r.Name, r.Quantity)));
        await using (var context = db.CreateContext(tenant.TenantId))
        {
            Assert.Equal(2, await context.ServiceResourceTypes.CountAsync(Ct));
        }

        // Switching off a type the service needs would leave it with no slots at all, so it is refused by name.
        Assert.Equal((409, "resource_type.in_use"), await owner.RefusedAsync(HttpMethod.Put, $"/api/resource-types/{laser.Id}", new SaveResourceTypeRequest(IsActive: false)));

        // Dropping one requirement leaves exactly the other.
        updated = await owner.PutAsync<ServiceView>($"/api/services/{service.Id}/resource-types", new SetRequiredResourcesRequest([new RequiredResourceRequest(room.Id)]));
        Assert.Equal(["Treatment room"], updated.ResourceTypes.Select(r => r.Name));
        Assert.False((await owner.PutAsync<ResourceTypeView>($"/api/resource-types/{laser.Id}", new SaveResourceTypeRequest(IsActive: false))).IsActive);

        Assert.Equal((409, "resource.name_taken"), await owner.RefusedAsync(HttpMethod.Post, "/api/resources", new SaveResourceRequest("Room 1", room.Id, location.Id)));
    }

    [Fact]
    public async Task A_group_class_with_a_deposit_variants_and_a_category_round_trips()
    {
        var (owner, _) = await NewBusinessAsync();
        var category = await owner.PostAsync<CategoryView>("/api/service-categories", new SaveCategoryRequest("Classes"));
        Assert.Equal((409, "category.name_taken"), await owner.RefusedAsync(HttpMethod.Post, "/api/service-categories", new SaveCategoryRequest("Classes")));

        var created = await owner.PostAsync<ServiceView>("/api/services", new SaveServiceRequest(
            "Yoga", category.Id, "Bring a mat", 60, 0, 10, 600, DepositType.Percentage, 25, Capacity: 8, "#0E7490", DeliveryMode.Either, IsBookableOnline: false));
        await owner.PostAsync<ServiceView>($"/api/services/{created.Id}/variants", new SaveVariantRequest("Short", 30, 600));
        var withBoth = await owner.PostAsync<ServiceView>($"/api/services/{created.Id}/variants", new SaveVariantRequest("Long", 45, 900));
        var longOne = withBoth.Variants.Single(v => v.Name == "Long");
        await owner.PutAsync<ServiceView>($"/api/services/{created.Id}/variants/{longOne.Id}", new SaveVariantRequest(IsActive: false));

        // Only the description changes; everything omitted keeps its value.
        var saved = await owner.PutAsync<ServiceView>($"/api/services/{created.Id}", new SaveServiceRequest(Description: ""));

        Assert.Equal(created with { Description = null, Variants = saved.Variants, LocationIds = saved.LocationIds, ResourceTypes = saved.ResourceTypes }, saved);
        Assert.Equal((8, DepositType.Percentage, 25m, DeliveryMode.Either, false), (saved.Capacity, saved.DepositType, saved.DepositValue, saved.DeliveryMode, saved.IsBookableOnline));
        Assert.Equal([("Short", 30, 600m, true), ("Long", 45, 900m, false)], saved.Variants.Select(v => (v.Name, v.DurationMinutes, v.Price, v.IsActive)));
    }

    [Fact]
    public async Task A_location_policy_overrides_the_business_default_until_it_is_removed()
    {
        var (owner, _) = await NewBusinessAsync();
        var first = await owner.OnlyLocationAsync();
        var second = await owner.PostAsync<LocationView>("/api/locations", new SaveLocationRequest("Second"));
        await owner.PutAsync<PolicyView>("/api/booking-policy", new SavePolicyRequest(
            SameDayCutoffTime: "16:00", LateCancellationFeeType: FeeType.Percentage, LateCancellationFeeValue: 50, NoShowFeeValue: 300, AnyStaffStrategy: AnyStaffStrategy.RoundRobin));

        var own = await owner.PutAsync<PolicyView>($"/api/locations/{second.Id}/booking-policy", new SavePolicyRequest(MinLeadTimeMinutes: 240, SlotMode: SlotMode.BackToBack));

        // The override starts from what was in force, so the fee and cutoff did not silently reset.
        Assert.Equal((false, 240, SlotMode.BackToBack, "16:00", 50m), (own.IsBusinessDefault, own.MinLeadTimeMinutes, own.SlotMode, own.SameDayCutoffTime, own.LateCancellationFeeValue));
        var fallback = await owner.GetAsync<PolicyView>($"/api/locations/{first.Id}/booking-policy");
        Assert.Equal((true, 60, SlotMode.Grid, AnyStaffStrategy.RoundRobin), (fallback.IsBusinessDefault, fallback.MinLeadTimeMinutes, fallback.SlotMode, fallback.AnyStaffStrategy));

        using var removed = await owner.SendAsync(HttpMethod.Delete, $"/api/locations/{second.Id}/booking-policy");
        Assert.True(removed.IsSuccessStatusCode);
        Assert.True((await owner.GetAsync<PolicyView>($"/api/locations/{second.Id}/booking-policy")).IsBusinessDefault);
    }

    [Fact]
    public async Task Intake_fields_are_asked_for_their_own_service_or_for_all()
    {
        var (owner, _) = await NewBusinessAsync();
        var services = await owner.GetAsync<List<ServiceView>>("/api/services");
        await owner.PostAsync<CustomFieldView>("/api/custom-fields", new SaveCustomFieldRequest(services[0].Id, "Date of birth", CustomFieldType.Date, IsRequired: true));
        var everywhere = await owner.PostAsync<CustomFieldView>("/api/custom-fields",
            new SaveCustomFieldRequest(null, "How did you find us?", CustomFieldType.Select, ["Friend", "Google"], DisplayOrder: 1));

        Assert.Equal(["Date of birth", "How did you find us?"],
            (await owner.GetAsync<List<CustomFieldView>>($"/api/custom-fields?serviceId={services[0].Id}")).Select(f => f.Label));
        Assert.Equal(["How did you find us?"],
            (await owner.GetAsync<List<CustomFieldView>>($"/api/custom-fields?serviceId={services[1].Id}")).Select(f => f.Label));

        var renamed = await owner.PutAsync<CustomFieldView>($"/api/custom-fields/{everywhere.Id}", new SaveCustomFieldRequest(Label: "Heard of us from"));
        Assert.Equal(["Friend", "Google"], renamed.Options);
        using var removed = await owner.SendAsync(HttpMethod.Delete, $"/api/custom-fields/{everywhere.Id}");
        Assert.True(removed.IsSuccessStatusCode);
        Assert.Single(await owner.GetAsync<List<CustomFieldView>>("/api/custom-fields"));
    }

    [Fact]
    public async Task Malformed_lists_are_a_named_400_and_never_a_500()
    {
        var (owner, _) = await NewBusinessAsync();
        var location = await owner.OnlyLocationAsync();
        var staff = await owner.OnlyStaffAsync();

        Assert.Equal((400, "location.hours"), await owner.RefusedAsync(HttpMethod.Put, $"/api/locations/{location.Id}/hours", new { hours = new object?[] { null } }));
        Assert.Equal((400, "staff.services"), await owner.RefusedAsync(HttpMethod.Put, $"/api/staff/{staff.Id}/services", new { services = new object?[] { null } }));
        Assert.Equal((400, "schedule.effective_to"), await owner.RefusedAsync(HttpMethod.Put, $"/api/staff/{staff.Id}/schedule",
            new ChangeScheduleRequest(location.Id, null, DateOnly.MaxValue, [])));
        Assert.Equal((400, "time_off.dates"), await owner.RefusedAsync(HttpMethod.Post, $"/api/staff/{staff.Id}/time-off", new AddTimeOffRequest(DateOnly.MaxValue)));
        Assert.Equal((400, "service.price"), await owner.RefusedAsync(HttpMethod.Post, "/api/services", new SaveServiceRequest("X", DurationMinutes: 30, Price: decimal.MaxValue)));
    }
}
