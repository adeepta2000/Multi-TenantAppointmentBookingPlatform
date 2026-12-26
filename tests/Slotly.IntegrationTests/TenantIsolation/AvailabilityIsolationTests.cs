using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Slotly.Application.Common;
using Slotly.Application.Scheduling;
using Slotly.Domain.Scheduling;
using Slotly.Infrastructure.Persistence;
using Slotly.IntegrationTests.Support;

namespace Slotly.IntegrationTests.TenantIsolation;

/// <summary>
/// Layer 4 cases for the availability query (BR-01). It reads through <see cref="TenantQueryBatch"/>, which is on the
/// raw-SQL allow-list, and answers from a cache: two more ways than usual to meet another tenant's data.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class AvailabilityIsolationTests(SqlServerDatabaseFixture db, AvailabilityIsolationTests.TwoShops two) : IClassFixture<AvailabilityIsolationTests.TwoShops>
{
    public sealed class TwoShops(SqlServerDatabaseFixture db) : IAsyncLifetime
    {
        public AvailabilityHost Host { get; } = new(db);
        public AvailabilityShop A { get; private set; } = null!;
        public AvailabilityShop B { get; private set; } = null!;

        public async ValueTask InitializeAsync() => (A, B) = (await AvailabilityShop.OpenAsync(db), await AvailabilityShop.OpenAsync(db));

        public ValueTask DisposeAsync() => Host.DisposeAsync();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Bs_location_service_and_staff_are_not_found_as_A_even_once_B_has_cached_them()
    {
        var (a, b) = (two.A, two.B);
        Assert.Equal(8, (await two.Host.Api.FindAsync(b.TenantId, b.Ask(staff: b.Staff[0]))).Slots.Count); // control, and now cached

        AvailabilityRequest[] attempts =
        [
            b.Ask(),
            b.Ask(staff: b.Staff[0]),
            a.Ask() with { LocationId = b.Location },
            a.Ask() with { Services = [new ServiceChoice(b.Service)] },
            a.Ask() with { Services = [new ServiceChoice(a.Service), new ServiceChoice(b.Service)] },
            a.Ask(staff: b.Staff[0]),
        ];
        foreach (var attempt in attempts)
        {
            Assert.Equal(ResultStatus.NotFound, (await two.Host.Api.TryFindAsync(a.TenantId, attempt)).Status);
        }

        Assert.Equal(8, (await two.Host.Api.FindAsync(a.TenantId, a.Ask(staff: a.Staff[0]))).Slots.Count); // control: A's own ids work
    }

    [Fact]
    public async Task A_booking_row_of_B_that_names_As_staff_is_refused_by_the_database()
    {
        var a = await AvailabilityShop.OpenAsync(db);

        // Straight into the table, so nothing but the composite foreign key can stop it.
        var refused = await Assert.ThrowsAsync<SqlException>(() => two.Host.Bookings.BookAsync(two.B, a.StaffIds[0], AvailabilityShop.Day, hour: 9));

        Assert.Contains("FK_Bookings_StaffMembers", refused.Message, StringComparison.Ordinal);
        Assert.Equal(8, (await two.Host.Api.StartsAsync(a)).Count);
    }

    [Fact]
    public async Task A_change_at_A_leaves_Bs_cache_alone()
    {
        var (a, b) = (await AvailabilityShop.OpenAsync(db), await AvailabilityShop.OpenAsync(db));
        await two.Host.Api.StartsAsync(b);
        var loads = two.Host.Bookings.Loads;

        await two.Host.Api.ChangeAsync(a.TenantId, async context =>
            context.Add(StaffBreak.OneOff(await context.StaffMembers.Select(s => s.Id).SingleAsync(Ct), AvailabilityShop.Day, new(9, 0), new(10, 0), "Late", DateTimeOffset.UtcNow)));
        await two.Host.Api.StartsAsync(b);

        Assert.Equal(loads, two.Host.Bookings.Loads);
    }

    [Fact]
    public async Task The_query_batch_returns_only_the_current_tenants_rows()
    {
        await using var asA = db.CreateContext(two.A.TenantId);
        var batch = new TenantQueryBatch(asA);
        var everything = batch.Add(asA.StaffMembers.Select(s => new { s.TenantId }), r => r.GetInt64(0));
        var reachingForB = batch.Add(asA.StaffMembers.Where(s => s.TenantId == two.B.TenantId).Select(s => new { s.TenantId }), r => r.GetInt64(0));

        await batch.ExecuteAsync(Ct);

        Assert.Equal([two.A.TenantId], everything);
        Assert.Empty(reachingForB);
    }

    [Fact]
    public async Task The_query_batch_refuses_a_query_without_the_tenant_filter()
    {
        await using var asA = db.CreateContext(two.A.TenantId);
        await using var asNobody = db.CreateContext(tenantId: null);

        // A table without tenants, SQL that names a tenant but not through the filter, and no tenant at all.
        var tenantId = two.A.TenantId;
        Assert.Throws<InvalidOperationException>(() => new TenantQueryBatch(asA).Add(asA.Plans.Select(p => new { p.Id }), r => r.GetInt64(0)));
        Assert.Throws<InvalidOperationException>(() => new TenantQueryBatch(asA).Add(
            asA.Database.SqlQuery<long>($"SELECT Id AS Value FROM StaffMembers WHERE TenantId = {tenantId}"), r => r.GetInt64(0)));
        Assert.Throws<InvalidOperationException>(() => new TenantQueryBatch(asNobody).Add(asNobody.StaffMembers.Select(s => new { s.Id }), r => r.GetInt64(0)));
    }
}
