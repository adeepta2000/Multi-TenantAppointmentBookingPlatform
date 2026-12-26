using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Slotly.Application.Common;
using Slotly.Application.Scheduling;
using Slotly.Domain.Common;
using Slotly.Domain.Scheduling;
using Slotly.Domain.Scheduling.Availability;
using Slotly.Infrastructure.Persistence;
using Slotly.Infrastructure.Scheduling.Availability;
using Slotly.IntegrationTests.Support;

namespace Slotly.IntegrationTests.Scheduling;

/// <summary>
/// The availability query over SQL Server (spec §2.3): the right inputs reach the engine, in one round trip, and the
/// cache never serves a slot that a change has taken away. The engine's own rules are tested in Slotly.Domain.Tests.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class AvailabilityQueryTests(SqlServerDatabaseFixture db, AvailabilityQueryTests.Host host) : IClassFixture<AvailabilityQueryTests.Host>
{
    public sealed class Host(SqlServerDatabaseFixture db) : IAsyncDisposable
    {
        public AvailabilityHost Value { get; } = new(db);

        public ValueTask DisposeAsync() => Value.DisposeAsync();
    }

    private static readonly DateOnly Day = AvailabilityShop.Day;
    private static readonly string[] WholeDay = ["09:00", "10:00", "11:00", "12:00", "13:00", "14:00", "15:00", "16:00"];

    private readonly SlotlyApiFactory _api = host.Value.Api;
    private readonly TestBookings _bookings = host.Value.Bookings;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- Inputs ----------------------------------------------------------------------------------

    [Fact]
    public async Task Every_kind_of_input_in_the_database_reaches_the_engine()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        var staff = shop.StaffIds[0];
        Assert.Equal(WholeDay, await _api.StartsAsync(shop));

        await _bookings.BookAsync(shop, staff, Day, hour: 9);
        await _bookings.BookAsync(shop, staff, Day, hour: 10, status: 6); // cancelled: takes nothing
        await _api.ChangeAsync(shop.TenantId, async context =>
        {
            var now = DateTimeOffset.UtcNow;
            context.StaffBreaks.Add(StaffBreak.Recurring(staff, Day.DayOfWeek, new(12, 0), new(13, 0), "Lunch", now));
            context.StaffBreaks.Add(StaffBreak.OneOff(staff, Day, new(14, 0), new(14, 30), "Dentist", now));
            context.StaffBreaks.Add(StaffBreak.OneOff(staff, Day.AddDays(1), new(9, 0), new(17, 0), "Another day", now));
            context.StaffTimeOff.Add(StaffTimeOff.Create(staff, Day, Day, (new(15, 0), new(16, 0)), null, requiresApproval: false, now));
            context.StaffTimeOff.Add(StaffTimeOff.Create(staff, Day, Day, null, null, requiresApproval: true, now)); // only asked for
            var location = await context.Locations.Include(l => l.Holidays).SingleAsync(Ct);
            location.AddHoliday(Day, "Half day", new LocalTimeRange(new(16, 0), new(17, 0)), now);
        });

        Assert.Equal(["10:00", "11:00", "13:00"], await _api.StartsAsync(shop));
    }

    [Fact]
    public async Task A_schedule_change_inside_the_range_applies_from_its_date()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        await _api.ChangeAsync(shop.TenantId, async context =>
        {
            var staff = await context.StaffMembers.Include(s => s.Schedules).SingleAsync(Ct);
            var evenings = Enum.GetValues<DayOfWeek>().Select(d => new WeeklyBlock(d, new(15, 0), new(17, 0))).ToList();
            staff.ChangeWeeklySchedule(shop.LocationId, evenings, Day.AddDays(1), null, today: Day.AddDays(-10));
        });

        Assert.Equal([.. WholeDay, "15:00", "16:00", "15:00", "16:00"], await _api.StartsAsync(shop, shop.Ask(days: 3)));
    }

    [Fact]
    public async Task A_booking_with_a_colleague_takes_the_only_room()
    {
        var shop = await AvailabilityShop.OpenAsync(db, staffCount: 2);
        long room = 0;
        await _api.ChangeAsync(shop.TenantId, async context =>
        {
            var type = ResourceType.Create("Treatment room", DateTimeOffset.UtcNow);
            context.ResourceTypes.Add(type);
            await context.SaveChangesAsync(Ct);
            var only = Resource.Create(type.Id, shop.LocationId, "Room 1", DateTimeOffset.UtcNow);
            context.Resources.Add(only);
            (await context.Services.Include(s => s.ResourceTypes).SingleAsync(Ct)).RequireResources([(type.Id, 1)]);
            await context.SaveChangesAsync(Ct);
            room = only.Id;
        });
        await _bookings.BookAsync(shop, shop.StaffIds[0], Day, hour: 10, bufferAfter: 15, resourceId: room);

        Assert.Equal(["09:00", "12:00", "13:00", "14:00", "15:00", "16:00"], await _api.StartsAsync(shop, shop.Ask(staff: shop.Staff[1])));
    }

    [Fact]
    public async Task Options_and_personal_durations_decide_the_length()
    {
        var shop = await AvailabilityShop.OpenAsync(db, staffCount: 2);
        string shortCut = null!, longCut = null!;
        await _api.ChangeAsync(shop.TenantId, async context =>
        {
            var service = await context.Services.Include(s => s.Variants).SingleAsync(Ct);
            var (a, b) = (service.AddVariant("Short", 60, 600, 0, DateTimeOffset.UtcNow), service.AddVariant("Long", 120, 900, 1, DateTimeOffset.UtcNow));
            await context.SaveChangesAsync(Ct);
            (shortCut, longCut) = (a.PublicId, b.PublicId);
            var slow = await context.StaffMembers.Include(s => s.Services).ThenInclude(s => s.VariantOverrides).SingleAsync(s => s.Id == shop.StaffIds[1], Ct);
            slow.SetServices([new ServiceAssignment(shop.ServiceId, Variants: [new VariantOverride(b.Id, 180, null)])]);
        });

        async Task<string> LastAsync(string variant, int staff) =>
            (await _api.StartsAsync(shop, shop.Ask(staff: shop.Staff[staff]) with { Services = [new ServiceChoice(shop.Service, variant)] }))[^1];

        Assert.Equal(("16:00", "16:00"), (await LastAsync(shortCut, 0), await LastAsync(shortCut, 1)));
        Assert.Equal(("15:00", "14:00"), (await LastAsync(longCut, 0), await LastAsync(longCut, 1)));

        // The same rules as a booking's own terms: an option must be chosen, and must exist.
        Assert.Equal("service.variant_required", (await Assert.ThrowsAsync<DomainException>(() => _api.TryFindAsync(shop.TenantId, shop.Ask()))).Code);
        var unknown = shop.Ask() with { Services = [new ServiceChoice(shop.Service, shop.Service)] };
        Assert.Equal("service.variant_unknown", (await Assert.ThrowsAsync<DomainException>(() => _api.TryFindAsync(shop.TenantId, unknown))).Code);
    }

    [Fact]
    public async Task Two_services_together_need_somebody_who_does_both()
    {
        var shop = await AvailabilityShop.OpenAsync(db, staffCount: 2);
        string beard = null!;
        await _api.ChangeAsync(shop.TenantId, async context =>
        {
            var service = Service.Create(new ServiceDetails { Name = "Beard", DurationMinutes = 60, Price = 200 }, DateTimeOffset.UtcNow);
            service.OfferAt(shop.LocationId);
            context.Services.Add(service);
            await context.SaveChangesAsync(Ct);
            beard = service.PublicId;
            (await context.StaffMembers.Include(s => s.Services).SingleAsync(s => s.Id == shop.StaffIds[1], Ct)).AssignService(service.Id);
        });

        var both = await _api.FindAsync(shop.TenantId, shop.Ask() with { Services = [new ServiceChoice(shop.Service), new ServiceChoice(beard)] });

        Assert.All(both.Slots, s => Assert.Equal(shop.Staff[1], Assert.Single(s.Staff).Id));
        Assert.Equal("15:00", both.Slots[^1].Business.At.ToString("HH:mm"));
        Assert.Equal(2, (await _api.FindAsync(shop.TenantId, shop.Ask())).Slots[0].Staff.Count);
    }

    [Fact]
    public async Task The_locations_own_policy_replaces_the_business_default()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        await _api.ChangeAsync(shop.TenantId, context =>
        {
            context.BookingPolicies.Add(BookingPolicy.Create(shop.LocationId, new BookingRules { MaxHorizonDays = 60, SlotGranularityMinutes = 30, SameDayCutoffTime = new(12, 0) }));
            return Task.CompletedTask;
        });

        Assert.Equal(15, (await _api.StartsAsync(shop)).Count);

        // Noon on the day itself (06:00 UTC): same-day bookings have just closed.
        var atNoon = new SettableClock(Day.ToDateTime(new TimeOnly(6, 0)));
        var starts = await _api.AsAsync(shop.TenantId, async services =>
            (await ActivatorUtilities.CreateInstance<AvailabilityService>(services, atNoon).FindAsync(shop.Ask(days: 2), Ct)).Value!.Slots);
        Assert.All(starts, s => Assert.Equal(Day.AddDays(1), DateOnly.FromDateTime(s.Business.At.DateTime)));
        Assert.Equal(15, starts.Count);
    }

    [Fact]
    public async Task What_is_hidden_from_customers_is_still_open_to_staff()
    {
        var shop = await AvailabilityShop.OpenAsync(db, staffCount: 2);
        await _api.ChangeAsync(shop.TenantId, async context =>
        {
            var hidden = await context.StaffMembers.SingleAsync(s => s.Id == shop.StaffIds[1], Ct);
            hidden.Update(hidden.Details with { IsBookableOnline = false });
        });
        var dashboard = shop.Ask() with { Channel = BookingChannel.Dashboard };

        Assert.Single((await _api.FindAsync(shop.TenantId, shop.Ask())).Slots[0].Staff);
        Assert.Equal(2, (await _api.FindAsync(shop.TenantId, dashboard)).Slots[0].Staff.Count);
        Assert.Equal(ResultStatus.NotFound, (await _api.TryFindAsync(shop.TenantId, shop.Ask(staff: shop.Staff[1]))).Status);

        await _api.ChangeAsync(shop.TenantId, async context =>
        {
            var service = await context.Services.SingleAsync(Ct);
            service.Update(service.Details with { IsBookableOnline = false });
        });
        Assert.Equal(ResultStatus.NotFound, (await _api.TryFindAsync(shop.TenantId, shop.Ask())).Status);
        Assert.True((await _api.TryFindAsync(shop.TenantId, dashboard)).IsOk);
    }

    [Fact]
    public async Task A_customer_abroad_gets_their_own_time_next_to_the_locations()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        var view = await _api.FindAsync(shop.TenantId, shop.Ask() with { CustomerTimeZoneId = "Europe/London" });
        var first = view.Slots[0];

        Assert.Equal((AvailabilityShop.Zone, "Europe/London"), (view.TimeZoneId, view.CustomerTimeZoneId));
        Assert.Equal(DateTimeKind.Utc, first.StartUtc.Kind);
        Assert.Equal((Day.ToDateTime(new TimeOnly(3, 0)), "09:00"), (first.StartUtc, first.Business.At.ToString("HH:mm")));
        Assert.Equal(first.StartUtc, first.Customer.At.UtcDateTime);
        Assert.NotEqual(first.Business.At.Offset, first.Customer.At.Offset);
    }

    [Theory]
    [InlineData(-1, "availability.range")]
    [InlineData(IAvailabilityQuery.MaxDays, "availability.range")]
    public async Task A_range_that_makes_no_sense_is_refused(int lastDay, string code)
    {
        var shop = await AvailabilityShop.OpenAsync(db);

        Assert.Equal(code, (await _api.TryFindAsync(shop.TenantId, shop.Ask() with { To = Day.AddDays(lastDay) })).Code);
    }

    // ---- One round trip --------------------------------------------------------------------------

    [Fact]
    public async Task All_inputs_for_the_whole_range_come_in_one_round_trip()
    {
        var shop = await AvailabilityShop.OpenAsync(db, staffCount: 5);
        await _bookings.BookAsync(shop, shop.StaffIds[0], Day.AddDays(3), hour: 9);
        await using var context = db.CreateContext(shop.TenantId);
        await context.Database.OpenConnectionAsync(Ct);
        var connection = (SqlConnection)context.Database.GetDbConnection();
        connection.StatisticsEnabled = true;

        var loaded = await new AvailabilityInputLoader(context, _bookings, TimeProvider.System)
            .LoadAsync(shop.Location, [new ServiceChoice(shop.Service)], Day, Day.AddDays(6), Ct);

        Assert.Equal(1L, connection.RetrieveStatistics()["ServerRoundtrips"]);
        Assert.Equal((5, 1), (loaded!.Input.Staff.Count, loaded.Input.Bookings.Count));
        Assert.All(loaded.Input.Staff, s => Assert.Equal(9, s.Working.Count)); // 7 days and one more on each side
    }

    // ---- Cache -----------------------------------------------------------------------------------

    [Fact]
    public async Task A_second_request_is_answered_without_the_database()
    {
        var shop = await AvailabilityShop.OpenAsync(db, staffCount: 2);
        var first = await _api.FindAsync(shop.TenantId, shop.Ask(days: 7));
        var loads = _bookings.Loads;

        var again = await _api.FindAsync(shop.TenantId, shop.Ask(days: 7));
        var oneOfThem = await _api.FindAsync(shop.TenantId, shop.Ask(days: 2, staff: shop.Staff[1])); // the same (staff, date) entries

        Assert.Equal(loads, _bookings.Loads);
        Assert.Equal(first.Slots.Select(s => s.StartUtc), again.Slots.Select(s => s.StartUtc));
        Assert.Equal(16, oneOfThem.Slots.Count);
    }

    public static TheoryData<string> Changes => [.. ChangesByName.Keys];

    private static readonly Dictionary<string, Func<SlotlyDbContext, AvailabilityShop, Task>> ChangesByName = new()
    {
        ["time off"] = (c, s) => Add(c, StaffTimeOff.Create(s.StaffIds[0], Day, Day, null, null, false, DateTimeOffset.UtcNow)),
        ["break"] = (c, s) => Add(c, StaffBreak.OneOff(s.StaffIds[0], Day, new(9, 0), new(10, 0), "Late", DateTimeOffset.UtcNow)),
        ["schedule"] = async (c, s) => (await c.StaffMembers.Include(x => x.Schedules).SingleAsync(Ct)).ChangeWeeklySchedule(s.LocationId, [], Day, null, Day),
        ["opening hours"] = async (c, _) => (await c.Locations.Include(l => l.Hours).SingleAsync(Ct)).SetWeeklyHours([]),
        ["holiday"] = async (c, _) => (await c.Locations.Include(l => l.Holidays).SingleAsync(Ct)).AddHoliday(Day, "Eid", null, DateTimeOffset.UtcNow),
        ["service"] = async (c, _) =>
        {
            var service = await c.Services.SingleAsync(Ct);
            service.Update(service.Details with { DurationMinutes = 90 });
        },
        ["who performs it"] = async (c, _) => (await c.StaffMembers.Include(x => x.Services).SingleAsync(Ct)).SetServices([]),
        ["policy"] = async (c, _) =>
        {
            var policy = await c.BookingPolicies.SingleAsync(Ct);
            policy.Update(policy.Rules with { MaxHorizonDays = 1 });
        },
        ["staff member"] = async (c, _) => (await c.StaffMembers.SingleAsync(Ct)).Deactivate(),
    };

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task Saving_a_change_shows_in_the_very_next_answer(string change)
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        Assert.Equal(WholeDay, await _api.StartsAsync(shop)); // cached now

        await _api.ChangeAsync(shop.TenantId, context => ChangesByName[change](context, shop));

        Assert.NotEqual(WholeDay, await _api.StartsAsync(shop));
    }

    [Fact]
    public async Task A_change_no_slot_depends_on_keeps_the_cache()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        await _api.StartsAsync(shop);
        var loads = _bookings.Loads;

        await _api.ChangeAsync(shop.TenantId, context => Add(context, ServiceCategory.Create("Hair", 0, DateTimeOffset.UtcNow)));
        await _api.StartsAsync(shop);

        Assert.Equal(loads, _bookings.Loads);
    }

    [Fact]
    public async Task Inside_a_transaction_the_cache_is_invalidated_at_commit_and_not_before()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        var versions = _api.Services.GetRequiredService<SlotCacheVersion>();

        foreach (var commit in new[] { false, true })
        {
            var before = await versions.GetAsync(shop.TenantId, Ct);
            await _api.AsAsync(shop.TenantId, async services =>
            {
                var context = services.GetRequiredService<SlotlyDbContext>();
                await using var transaction = await context.Database.BeginTransactionAsync(Ct);
                await Add(context, StaffTimeOff.Create(shop.StaffIds[0], Day, Day, null, null, false, DateTimeOffset.UtcNow));
                await context.SaveChangesAsync(Ct);
                Assert.Equal(before, await versions.GetAsync(shop.TenantId, Ct)); // others still read the old rows
                await (commit ? transaction.CommitAsync(Ct) : transaction.RollbackAsync(Ct));
                return true;
            });

            Assert.Equal(commit, before != await versions.GetAsync(shop.TenantId, Ct));
        }
    }

    [Fact]
    public async Task A_cached_slot_still_disappears_when_the_lead_time_reaches_it()
    {
        var shop = await AvailabilityShop.OpenAsync(db); // 60 minutes' notice
        var clock = new SettableClock(Day.ToDateTime(new TimeOnly(1, 59))); // 07:59 in Dhaka

        Task<List<string>> StartsAsync() => _api.AsAsync(shop.TenantId, async services =>
        {
            var query = ActivatorUtilities.CreateInstance<AvailabilityService>(services, clock);
            return (await query.FindAsync(shop.Ask(), Ct)).Value!.Slots.Select(s => s.Business.At.ToString("HH:mm")).ToList();
        });

        Assert.Equal("09:00", (await StartsAsync())[0]);
        var loads = _bookings.Loads;
        clock.Now = clock.Now.AddMinutes(2); // 08:01

        Assert.Equal("10:00", (await StartsAsync())[0]);
        Assert.Equal(loads, _bookings.Loads);
    }

    [Fact]
    public async Task Entries_are_keyed_by_tenant_location_service_staff_and_date_and_live_five_minutes()
    {
        var redis = new FakeRedis();
        await using var one = new AvailabilityHost(db, redis);
        var shop = await AvailabilityShop.OpenAsync(db, staffCount: 2);
        await one.Api.FindAsync(shop.TenantId, shop.Ask(days: 7));

        var expected = from staff in shop.StaffIds from day in Enumerable.Range(0, 7) select $"availability:v1:{shop.TenantId}:0:{shop.Location}:{shop.Service}:{staff}:{Day.AddDays(day):yyyyMMdd}";
        foreach (var key in expected)
        {
            await EventuallyAsync(() => redis.Entries.ContainsKey(key), $"{key} is not in: {string.Join(", ", redis.Entries.Keys)}");
            Assert.InRange(redis.Entries[key].Ttl!.Value, TimeSpan.FromMinutes(4.9), TimeSpan.FromMinutes(5));
        }

        Assert.All(redis.Entries.Keys.Where(k => k.StartsWith("availability:", StringComparison.Ordinal)), k => Assert.StartsWith($"availability:v1:{shop.TenantId}:", k));
    }

    [Fact]
    public async Task Two_API_instances_share_the_cache_and_a_change_on_one_reaches_the_other_at_once()
    {
        var redis = new FakeRedis();
        await using var one = new AvailabilityHost(db, redis);
        await using var two = new AvailabilityHost(db, redis);
        var shop = await AvailabilityShop.OpenAsync(db);

        await one.Api.StartsAsync(shop);
        await EventuallyAsync(() => redis.Entries.Keys.Count(k => k.Contains(shop.Location, StringComparison.Ordinal)) == 2, "setup and one day");
        Assert.Equal(WholeDay, await two.Api.StartsAsync(shop));
        Assert.Equal((1, 0), (one.Bookings.Loads, two.Bookings.Loads));

        await one.Api.ChangeAsync(shop.TenantId, context => ChangesByName["break"](context, shop));

        Assert.Equal(WholeDay[1..], await two.Api.StartsAsync(shop)); // although it holds the old day in memory
    }

    [Fact]
    public async Task Without_Redis_slots_are_computed_and_changes_are_still_saved()
    {
        var redis = new FakeRedis();
        await using var one = new AvailabilityHost(db, redis);
        var shop = await AvailabilityShop.OpenAsync(db);
        Assert.Equal(WholeDay, await one.Api.StartsAsync(shop));

        redis.IsDown = true;
        await one.Api.ChangeAsync(shop.TenantId, context => ChangesByName["break"](context, shop));

        Assert.Equal(WholeDay[1..], await one.Api.StartsAsync(shop));
    }

    private static Task Add(SlotlyDbContext context, object row)
    {
        context.Add(row);
        return Task.CompletedTask;
    }

    private static async Task EventuallyAsync(Func<bool> condition, string expectation)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(20, Ct);
        }

        Assert.True(condition(), expectation);
    }

    private sealed class SettableClock(DateTime utc) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
