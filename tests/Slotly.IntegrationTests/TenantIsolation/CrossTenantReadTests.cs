using Microsoft.EntityFrameworkCore;
using Slotly.IntegrationTests.Support;

namespace Slotly.IntegrationTests.TenantIsolation;

/// <summary>
/// LAYER 4 (data level): authenticated as Tenant A, actively try to read Tenant B's data.
/// HTTP-level cases (404-not-403, forged JWT tenant claim) join these once endpoints exist.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class CrossTenantReadTests(SqlServerDatabaseFixture db)
{
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Listing_as_A_returns_only_A_rows_for_every_tenant_scoped_table()
    {
        await using var asA = db.CreateContext(db.TenantA);

        Assert.All(await asA.ProbeCustomers.ToListAsync(Ct), c => Assert.Equal(db.TenantA, c.TenantId));
        Assert.All(await asA.ProbeNotes.ToListAsync(Ct), n => Assert.Equal(db.TenantA, n.TenantId));
        Assert.All(await asA.TenantSettings.ToListAsync(Ct), s => Assert.Equal(db.TenantA, s.TenantId));
        Assert.All(await asA.TenantDomains.ToListAsync(Ct), d => Assert.Equal(db.TenantA, d.TenantId));
        Assert.All(await asA.ApiKeys.ToListAsync(Ct), k => Assert.Equal(db.TenantA, k.TenantId));
        Assert.NotEmpty(await asA.ApiKeys.ToListAsync(Ct));

        Assert.NotEmpty(await asA.ProbeCustomers.ToListAsync(Ct));
        Assert.DoesNotContain(await asA.ProbeCustomers.Select(c => c.Id).ToListAsync(Ct), id => id == db.CustomerOfB);
    }

    [Fact]
    public async Task B_row_is_invisible_to_A_by_id_by_public_id_and_by_Find()
    {
        await using var asA = db.CreateContext(db.TenantA);

        Assert.Null(await asA.ProbeCustomers.FindAsync([db.CustomerOfB], Ct));
        Assert.Null(await asA.ProbeCustomers.FirstOrDefaultAsync(c => c.Id == db.CustomerOfB, Ct));
        Assert.Null(await asA.ProbeCustomers.FirstOrDefaultAsync(c => c.PublicId == db.CustomerOfBPublicId, Ct));
        Assert.Equal(0, await asA.ProbeNotes.CountAsync(n => n.ProbeCustomerId == db.CustomerOfB, Ct));
    }

    [Fact]
    public async Task B_api_keys_are_invisible_to_A_even_by_their_platform_unique_prefix()
    {
        Assert.True(Slotly.Domain.Tenancy.ApiKey.TryGetPrefix(db.ApiKeyOfB, out var prefixOfB));
        await using var asA = db.CreateContext(db.TenantA);

        Assert.Null(await asA.ApiKeys.FirstOrDefaultAsync(k => k.KeyPrefix == prefixOfB, Ct));
    }

    [Fact]
    public async Task The_tenant_row_of_B_is_invisible_to_A()
    {
        await using var asA = db.CreateContext(db.TenantA);

        var visible = await asA.Tenants.Select(t => t.Id).ToListAsync(Ct);

        Assert.Equal([db.TenantA], visible);
    }

    [Fact]
    public async Task Include_does_not_pull_in_another_tenants_children()
    {
        await using var asA = db.CreateContext(db.TenantA);

        var customers = await asA.ProbeCustomers.Include(c => c.Notes).ToListAsync(Ct);

        Assert.All(customers.SelectMany(c => c.Notes), n => Assert.Equal(db.TenantA, n.TenantId));
    }

    [Fact]
    public async Task With_no_tenant_resolved_queries_fail_closed_and_return_nothing()
    {
        await using var noTenant = db.CreateContext(tenantId: null);

        Assert.Empty(await noTenant.ProbeCustomers.ToListAsync(Ct));
        Assert.Empty(await noTenant.TenantSettings.ToListAsync(Ct));
        Assert.Empty(await noTenant.Tenants.ToListAsync(Ct));
    }

    [Fact]
    public async Task FromSql_is_composed_with_the_tenant_filter()
    {
        // FromSql on a DbSet is still filtered: EF wraps the raw SQL and applies the query filter.
        // (ExecuteSql, Dapper and views are NOT: those must carry TenantId by hand - CLAUDE.md Rule 1.)
        await using var asA = db.CreateContext(db.TenantA);

        var rows = await asA.ProbeCustomers.FromSql($"SELECT * FROM ProbeCustomers").ToListAsync(Ct);

        Assert.NotEmpty(rows);
        Assert.All(rows, c => Assert.Equal(db.TenantA, c.TenantId));
    }

    [Fact]
    public async Task Same_context_type_isolates_per_instance_A_and_B_see_different_rows()
    {
        // The model (and its filter) is built once and cached; the tenant must be bound per instance.
        await using var asA = db.CreateContext(db.TenantA);
        await using var asB = db.CreateContext(db.TenantB);

        var aIds = await asA.ProbeCustomers.Select(c => c.TenantId).Distinct().ToListAsync(Ct);
        var bIds = await asB.ProbeCustomers.Select(c => c.TenantId).Distinct().ToListAsync(Ct);

        Assert.Equal([db.TenantA], aIds);
        Assert.Equal([db.TenantB], bIds);
    }
}
