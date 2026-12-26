using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Slotly.Domain.Scheduling;
using Slotly.Infrastructure.Scheduling.Availability;
using Slotly.IntegrationTests.Support;

namespace Slotly.IntegrationTests.Scheduling;

/// <summary>
/// The performance requirement of spec §1.6: slots for one service across 7 days and 5 staff in under 300 ms. Measured
/// through the production service against SQL Server, on a calendar that is busy and a bookings table that is not empty.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class AvailabilityPerformanceTests(SqlServerDatabaseFixture db, ITestOutputHelper output)
{
    private const int TargetMs = 300;

    /// <summary>Not the target but an alarm: nested subqueries once made this 1,600 ms.</summary>
    private const int ColdPlansMs = 1000;

    [Fact]
    public async Task Slots_for_7_days_and_5_staff_take_under_300_ms()
    {
        await using var host = new AvailabilityHost(db);
        var shop = await BusyShopAsync(host);
        var request = shop.Ask(days: 7);
        var versions = host.Api.Services.GetRequiredService<SlotCacheVersion>();

        async Task<double> TimeAsync()
        {
            var watch = Stopwatch.StartNew();
            var view = await host.Api.FindAsync(shop.TenantId, request);
            watch.Stop();
            Assert.InRange(view.Slots.Count, 20, 7 * 32);
            return watch.Elapsed.TotalMilliseconds;
        }

        // Every query compiled for the first time, by EF and by SQL Server: once per process.
        var first = await TimeAsync();

        // The cache emptied before each run, as after a booking: database, engine and merge every time.
        var uncached = new List<double>();
        for (var i = 0; i < 50; i++)
        {
            await versions.RenewAsync(shop.TenantId);
            uncached.Add(await TimeAsync());
        }

        var loads = host.Bookings.Loads;
        var cached = new List<double>();
        for (var i = 0; i < 50; i++)
        {
            cached.Add(await TimeAsync());
        }

        Assert.Equal(51, loads);
        Assert.Equal(loads, host.Bookings.Loads);
        // SQL Server drops its plans when it restarts or runs short of memory, and the next request pays for compiling
        // them again: far more than running them. Only this throwaway database's plans are cleared.
        var cold = new List<double>();
        for (var i = 0; i < 15; i++)
        {
            await host.Bookings.ExecuteAsync("ALTER DATABASE SCOPED CONFIGURATION CLEAR PROCEDURE_CACHE;");
            await versions.RenewAsync(shop.TenantId);
            cold.Add(await TimeAsync());
        }

        output.WriteLine($"7 days x 5 staff. First call in the process: {first:F1} ms");
        output.WriteLine($"Cache empty, n=50: {Summary(uncached)}");
        output.WriteLine($"Cache warm,  n=50: {Summary(cached)}");
        output.WriteLine($"No query plans, n=15: {Summary(cold)}");

        // Medians: on a machine short of memory SQL Server drops plans in the middle of the first series too.
        Assert.True(Percentile(uncached, 0.5) < TargetMs, $"Cache empty: {Summary(uncached)}; the target is {TargetMs} ms.");
        Assert.True(Percentile(cold, 0.5) < ColdPlansMs, $"No query plans: {Summary(cold)}. The input queries have become expensive to compile.");
    }

    /// <summary>
    /// A 15-minute grid, buffers, a daily lunch, one day off, four rooms for five people, and up to 7 bookings per person
    /// per day for 60 days, among 40,000 bookings of other businesses.
    /// </summary>
    private async Task<AvailabilityShop> BusyShopAsync(AvailabilityHost host)
    {
        var shop = await AvailabilityShop.OpenAsync(db, staffCount: 5);
        var rooms = new List<Resource>();
        await host.Api.ChangeAsync(shop.TenantId, async context =>
        {
            var now = DateTimeOffset.UtcNow;
            var type = ResourceType.Create("Treatment room", now);
            context.ResourceTypes.Add(type);
            await context.SaveChangesAsync();
            rooms.AddRange(Enumerable.Range(1, 4).Select(i => Resource.Create(type.Id, shop.LocationId, $"Room {i}", now)));
            context.Resources.AddRange(rooms);

            var service = await context.Services.Include(s => s.ResourceTypes).SingleAsync();
            service.Update(service.Details with { DurationMinutes = 30, BufferAfterMinutes = 10 });
            service.RequireResources([(type.Id, 1)]);
            var policy = await context.BookingPolicies.SingleAsync();
            policy.Update(policy.Rules with { SlotGranularityMinutes = 15 });

            foreach (var staff in shop.StaffIds)
            {
                context.StaffBreaks.AddRange(Enum.GetValues<DayOfWeek>().Select(d => StaffBreak.Recurring(staff, d, new(13, 0), new(14, 0), "Lunch", now)));
            }

            var dayOff = AvailabilityShop.Day.AddDays(2);
            context.StaffTimeOff.Add(StaffTimeOff.Create(shop.StaffIds[4], dayOff, dayOff, null, null, false, now));
        });

        for (var other = 0; other < 8; other++)
        {
            await host.Bookings.ExecuteAsync(
                TestBookings.InsertSql($"""
                    SELECT p.Id AS StaffId, DATEADD(HOUR, n.i, CAST('{AvailabilityShop.Day.AddDays(-20):yyyy-MM-dd}' AS DATETIME2)) AS StartUtc
                    FROM StaffMembers p CROSS JOIN (SELECT TOP (1000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS i FROM sys.all_columns) n
                    WHERE p.TenantId = @tenant
                    """),
                TestBookings.Parameters(await AvailabilityShop.OpenAsync(db, staffCount: 5), minutes: 30, bufferAfter: 10));
        }

        // 40 minutes occupied from every full hour. Staff i uses room i; the fifth shares room 1.
        foreach (var (staff, index) in shop.StaffIds.Select((s, i) => (s, i)))
        {
            await host.Bookings.ExecuteAsync(
                TestBookings.InsertSql($"""
                    SELECT {staff} AS StaffId, s AS StartUtc
                    FROM (SELECT TOP (60) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS d FROM sys.all_columns) d
                    CROSS JOIN (VALUES (3), (4), (5), (6), (8), (9), (10)) h(h)
                    CROSS APPLY (SELECT DATEADD(HOUR, h, DATEADD(DAY, d - 20, CAST('{AvailabilityShop.Day:yyyy-MM-dd}' AS DATETIME2))) AS s) t
                    WHERE (d + h + {index}) % 3 > 0 OR {index} < 2
                    """),
                TestBookings.Parameters(shop, minutes: 30, bufferAfter: 10, resourceId: rooms[index % 4].Id));
        }

        return shop;
    }

    private static double Percentile(List<double> times, double fraction) => times.Order().ElementAt((int)Math.Ceiling(times.Count * fraction) - 1);

    private static string Summary(List<double> times) =>
        $"median {Percentile(times, 0.5):F1} ms, p95 {Percentile(times, 0.95):F1} ms, max {times.Max():F1} ms";
}
