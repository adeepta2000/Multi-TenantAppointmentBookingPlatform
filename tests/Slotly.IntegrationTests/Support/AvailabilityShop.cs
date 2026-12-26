using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Slotly.Application.Common;
using Slotly.Application.Scheduling;
using Slotly.Domain.Billing;
using Slotly.Domain.Scheduling;
using Slotly.Domain.Tenancy;
using Slotly.Infrastructure.Bookings;
using Slotly.Infrastructure.Persistence;
using Slotly.Infrastructure.Tenancy;

namespace Slotly.IntegrationTests.Support;

/// <summary>
/// A business to search for slots in: one location in Dhaka open 09:00 to 17:00 every day, one 60-minute service on
/// an hourly grid, and staff who all perform it and work all of those hours.
/// </summary>
public sealed record AvailabilityShop(long TenantId, long LocationId, string Location, long ServiceId, string Service, IReadOnlyList<long> StaffIds, IReadOnlyList<string> Staff)
{
    public const string Zone = "Asia/Dhaka";

    /// <summary>The booking page's host.</summary>
    public required string Host { get; init; }

    /// <summary>A date well inside the horizon and past any lead time, whatever the time now.</summary>
    public static readonly DateOnly Day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(10);

    public AvailabilityRequest Ask(int days = 1, string? staff = null) => new(Location, [new ServiceChoice(Service)], Day, Day.AddDays(days - 1), staff);

    public static async Task<AvailabilityShop> OpenAsync(SqlServerDatabaseFixture db, int staffCount = 1)
    {
        var now = DateTimeOffset.UtcNow;
        var slug = SignupClient.UniqueSlug("slots");
        long tenantId;
        await using (var platform = db.CreateContext(tenantId: null))
        {
            var plan = await platform.Plans.SingleAsync(p => p.Code == Plan.StarterCode);
            var tenant = Tenant.Create(
                slug, "Slot Salon", BusinessType.Salon, $"owner-{Guid.NewGuid():N}@example.test", "+8801711000099",
                Zone, "BDT", "en-GB", DayOfWeek.Saturday, plan.Id, now.UtcDateTime.AddDays(14), now);
            platform.Tenants.Add(tenant);
            await platform.SaveChangesAsync();
            tenantId = tenant.Id;
        }

        await using var context = db.CreateContext(tenantId);
        var week = Enum.GetValues<DayOfWeek>();
        var (open, close) = (new TimeOnly(9, 0), new TimeOnly(17, 0));

        var location = Slotly.Domain.Scheduling.Location.Create("Gulshan", Zone, null, now);
        location.SetWeeklyHours(week.Select(d => (d, open, close)));
        context.Locations.Add(location);
        context.BookingPolicies.Add(BookingPolicy.CreateDefault(minLeadTimeMinutes: 60, maxHorizonDays: 60, slotGranularityMinutes: 60, freeCancellationHours: 24));
        await context.SaveChangesAsync();

        var haircut = Slotly.Domain.Scheduling.Service.Create(new ServiceDetails { Name = "Haircut", DurationMinutes = 60, Price = 500 }, now);
        haircut.OfferAt(location.Id);
        context.Services.Add(haircut);
        await context.SaveChangesAsync();

        var staff = Enumerable.Range(1, staffCount).Select(i => StaffMember.Create(new StaffDetails($"Stylist {i}", DisplayOrder: i), now)).ToList();
        foreach (var person in staff)
        {
            person.AssignService(haircut.Id);
            foreach (var day in week)
            {
                person.AddWeeklySchedule(location.Id, day, open, close, new DateOnly(2026, 1, 1));
            }
        }

        context.StaffMembers.AddRange(staff);
        await context.SaveChangesAsync();
        return new AvailabilityShop(
            tenantId, location.Id, location.PublicId, haircut.Id, haircut.PublicId, staff.Select(s => s.Id).ToList(), staff.Select(s => s.PublicId).ToList())
        {
            Host = SlotlyApiFactory.SubdomainOf(slug),
        };
    }
}

public static class AvailabilityApi
{
    /// <summary>Runs work as a tenant, with the production services: interceptors, cache and all.</summary>
    public static Task<T> AsAsync<T>(this SlotlyApiFactory api, long tenantId, Func<IServiceProvider, Task<T>> work) =>
        api.Services.GetRequiredService<TenantScopeRunner>().RunAsync(tenantId, work);

    public static Task<Result<AvailabilityView>> TryFindAsync(this SlotlyApiFactory api, long tenantId, AvailabilityRequest request) =>
        api.AsAsync(tenantId, services => services.GetRequiredService<IAvailabilityQuery>().FindAsync(request, TestContext.Current.CancellationToken));

    public static async Task<AvailabilityView> FindAsync(this SlotlyApiFactory api, long tenantId, AvailabilityRequest request)
    {
        var found = await api.TryFindAsync(tenantId, request);
        Assert.True(found.IsOk, $"{found.Status} {found.Code}");
        return found.Value!;
    }

    /// <summary>Start times on the location's clock.</summary>
    public static async Task<List<string>> StartsAsync(this SlotlyApiFactory api, AvailabilityShop shop, AvailabilityRequest? request = null) =>
        (await api.FindAsync(shop.TenantId, request ?? shop.Ask())).Slots.Select(s => s.Business.At.ToString("HH:mm")).ToList();

    /// <summary>Changes data the way every service does: through the request's own DbContext.</summary>
    public static Task ChangeAsync(this SlotlyApiFactory api, long tenantId, Func<SlotlyDbContext, Task> change) =>
        api.AsAsync(tenantId, async services =>
        {
            var context = services.GetRequiredService<SlotlyDbContext>();
            await change(context);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
            return true;
        });
}

/// <summary>
/// The production source of taken time, plus what tests need: a count of how often inputs were loaded at all, and rows
/// written straight into the Bookings table, past the booking service and so past the cache invalidation too.
/// </summary>
public sealed class TestBookings(string connectionString) : IBookingOccupancySource
{
    private int _loads;

    public int Loads => _loads;

    public IQueryable<OccupancyRow> Bookings(SlotlyDbContext db, OccupancyScope scope)
    {
        Interlocked.Increment(ref _loads);
        return new BookingOccupancy(db).Bookings(db, scope);
    }

    public IQueryable<HeldResourceRow> HeldResources(SlotlyDbContext db, OccupancyScope scope) => new BookingOccupancy(db).HeldResources(db, scope);

    /// <summary>
    /// SQL that gives a tenant a customer and then inserts one booking per row of <paramref name="rows"/>, a query with the
    /// columns StaffId and StartUtc. The occupied interval is not in it: the database works that out.
    /// </summary>
    public static string InsertSql(string rows) => $"""
        IF NOT EXISTS (SELECT 1 FROM Customers WHERE TenantId = @tenant)
            INSERT INTO Customers (TenantId, PublicId, FirstName, LastName, Phone, AcceptsMarketing, TotalBookings, CompletedBookings, NoShowCount, TotalSpent, IsBlocked, CreatedAtUtc)
            VALUES (@tenant, LEFT(REPLACE(NEWID(), '-', ''), 26), 'Walk', 'In', '+8801700000000', 0, 0, 0, 0, 0, 0, SYSUTCDATETIME());
        DECLARE @ids TABLE (Id BIGINT);
        INSERT INTO Bookings (TenantId, PublicId, BookingReference, LocationId, ServiceId, StaffMemberId, CustomerId, StartUtc, EndUtc, StartLocal, EndLocal,
            DurationMinutes, BufferBeforeMinutes, BufferAfterMinutes, ServiceNameSnapshot, StaffNameSnapshot, PriceSnapshot, FreeCancellationHoursSnapshot,
            LateCancellationFeeTypeSnapshot, LateCancellationFeeValueSnapshot, NoShowFeeSnapshot, Status, Source, DepositAmount, DepositPaid, PaidAmount, CreatedAtUtc)
        OUTPUT inserted.Id INTO @ids
        SELECT @tenant, LEFT(REPLACE(NEWID(), '-', ''), 26), LEFT(REPLACE(NEWID(), '-', ''), 20), @location, @service, r.StaffId,
            (SELECT MIN(Id) FROM Customers WHERE TenantId = @tenant), r.StartUtc, DATEADD(MINUTE, @minutes, r.StartUtc),
            DATEADD(HOUR, 6, r.StartUtc), DATEADD(MINUTE, 360 + @minutes, r.StartUtc),
            @minutes, 0, @after, 'Haircut', 'Stylist', 500, 24, 1, 0, 0, @status, 3, 0, 0, 0, SYSUTCDATETIME()
        FROM ({rows}) r;
        IF @resource IS NOT NULL INSERT INTO BookingResources (TenantId, BookingId, ResourceId, CreatedAtUtc) SELECT @tenant, Id, @resource, SYSUTCDATETIME() FROM @ids;
        """;

    public static SqlParameter[] Parameters(AvailabilityShop shop, int minutes = 60, int bufferAfter = 0, long? resourceId = null, int status = 2) =>
    [
        new("tenant", shop.TenantId), new("location", shop.LocationId), new("service", shop.ServiceId), new("minutes", minutes), new("after", bufferAfter),
        new("resource", (object?)resourceId ?? DBNull.Value), new("status", status),
    ];

    /// <summary>A 60-minute booking at a local Dhaka hour (UTC+6 all year), confirmed unless told otherwise.</summary>
    public Task BookAsync(AvailabilityShop shop, long staffId, DateOnly date, int hour, int bufferAfter = 0, long? resourceId = null, int status = 2) =>
        ExecuteAsync(
            InsertSql("SELECT @staff AS StaffId, @start AS StartUtc"),
            [
                .. Parameters(shop, 60, bufferAfter, resourceId, status), new SqlParameter("staff", staffId),
                new SqlParameter("start", System.Data.SqlDbType.DateTime2) { Value = date.ToDateTime(new TimeOnly(hour, 0)).AddHours(-6) },
            ]);

    public async Task ExecuteAsync(string sql, params SqlParameter[] parameters)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync();
    }
}

/// <summary>
/// Stands in for Redis where a test needs two API instances to share it, or needs it to be down. Not a
/// MemoryDistributedCache, so HybridCache uses it as its second level exactly as it would Redis.
/// </summary>
public sealed class FakeRedis : IDistributedCache
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (byte[] Value, TimeSpan? Ttl)> _entries = new();

    public bool IsDown { get; set; }

    public IReadOnlyDictionary<string, (byte[] Value, TimeSpan? Ttl)> Entries => _entries;

    public byte[]? Get(string key) => IsDown ? throw new InvalidOperationException("Redis is down.") : _entries.TryGetValue(key, out var e) ? e.Value : null;

    public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => Task.FromResult(Get(key));

    public void Set(string key, byte[] value, DistributedCacheEntryOptions options)
    {
        _entries[key] = IsDown ? throw new InvalidOperationException("Redis is down.") : (value, options.AbsoluteExpirationRelativeToNow);
    }

    public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
    {
        Set(key, value, options);
        return Task.CompletedTask;
    }

    public void Refresh(string key)
    {
    }

    public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask;

    public void Remove(string key) => _entries.TryRemove(key, out _);

    public Task RemoveAsync(string key, CancellationToken token = default)
    {
        Remove(key);
        return Task.CompletedTask;
    }
}

/// <summary>The production API over the test database, counting input loads, with a stand-in Redis if asked for.</summary>
public sealed class AvailabilityHost : IAsyncDisposable
{
    public AvailabilityHost(SqlServerDatabaseFixture db, FakeRedis? redis = null)
    {
        Bookings = new TestBookings(db.ConnectionString);
        Api = new SlotlyApiFactory(db, services: services =>
        {
            services.AddScoped<IBookingOccupancySource>(_ => Bookings);
            if (redis is not null)
            {
                services.AddSingleton<IDistributedCache>(redis);
            }
        });
    }

    public SlotlyApiFactory Api { get; }

    public TestBookings Bookings { get; }

    public ValueTask DisposeAsync() => Api.DisposeAsync();
}
