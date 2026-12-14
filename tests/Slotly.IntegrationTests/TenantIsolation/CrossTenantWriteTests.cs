using Microsoft.EntityFrameworkCore;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Domain.Tenancy;
using Slotly.Domain.Throwaway;
using Slotly.IntegrationTests.Support;

namespace Slotly.IntegrationTests.TenantIsolation;

/// <summary>
/// LAYER 2 + LAYER 4: the SaveChanges interceptor and the TenantId concurrency token, attacked from
/// Tenant A against Tenant B's rows. Every attempt must fail and leave B's data untouched.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class CrossTenantWriteTests(SqlServerDatabaseFixture db)
{
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Insert_stamps_TenantId_from_the_resolved_context()
    {
        await using var asA = db.CreateContext(db.TenantA);
        var customer = ProbeCustomer.Create("Stamped", UniquePhone(), DateTimeOffset.UtcNow);

        asA.ProbeCustomers.Add(customer);
        await asA.SaveChangesAsync(Ct);

        Assert.Equal(db.TenantA, customer.TenantId);
        Assert.Equal(DateTimeKind.Utc, customer.CreatedAtUtc.Kind);
    }

    [Fact]
    public async Task Insert_for_another_tenant_is_rejected()
    {
        await using var asA = db.CreateContext(db.TenantA);
        var customer = ProbeCustomer.Create("Smuggled", UniquePhone(), DateTimeOffset.UtcNow);
        customer.TenantId = db.TenantB;

        asA.ProbeCustomers.Add(customer);

        await Assert.ThrowsAsync<TenantIsolationViolationException>(() => asA.SaveChangesAsync(Ct));
        await AssertBHasNoCustomerNamed("Smuggled");
    }

    [Fact]
    public async Task Insert_without_a_resolved_tenant_is_rejected()
    {
        await using var noTenant = db.CreateContext(tenantId: null);

        noTenant.ProbeCustomers.Add(ProbeCustomer.Create("Orphan", UniquePhone(), DateTimeOffset.UtcNow));

        await Assert.ThrowsAsync<TenantIsolationViolationException>(() => noTenant.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Entity_loaded_as_B_and_updated_as_A_is_rejected()
    {
        var loadedAsB = await LoadCustomerOfBDetached();

        await using var asA = db.CreateContext(db.TenantA);
        asA.ProbeCustomers.Attach(loadedAsB);
        loadedAsB.Rename("Hijacked by A");

        await Assert.ThrowsAsync<TenantIsolationViolationException>(() => asA.SaveChangesAsync(Ct));
        await AssertCustomerOfBUnchanged();
    }

    [Fact]
    public async Task Entity_loaded_as_B_and_deleted_as_A_is_rejected()
    {
        var loadedAsB = await LoadCustomerOfBDetached();

        await using var asA = db.CreateContext(db.TenantA);
        asA.ProbeCustomers.Remove(loadedAsB);

        await Assert.ThrowsAsync<TenantIsolationViolationException>(() => asA.SaveChangesAsync(Ct));
        await AssertCustomerOfBUnchanged();
    }

    [Fact]
    public async Task Moving_a_row_to_another_tenant_is_rejected()
    {
        await using var asA = db.CreateContext(db.TenantA);
        var own = ProbeCustomer.Create("Mover", UniquePhone(), DateTimeOffset.UtcNow);
        asA.ProbeCustomers.Add(own);
        await asA.SaveChangesAsync(Ct);

        own.TenantId = db.TenantB;

        await Assert.ThrowsAsync<TenantIsolationViolationException>(() => asA.SaveChangesAsync(Ct));
        await AssertBHasNoCustomerNamed("Mover");
    }

    [Fact]
    public async Task Forged_detached_update_is_stopped_by_the_TenantId_concurrency_token()
    {
        // The hardest case for the interceptor: B's row, detached, with TenantId forged to A before
        // being attached via Update(). Original and current TenantId both read A, so the interceptor
        // passes - but TenantId is a concurrency token, so the UPDATE is
        // "WHERE Id = @id AND TenantId = A", matches no row, and EF refuses.
        var forged = await LoadCustomerOfBDetached();
        forged.TenantId = db.TenantA;
        forged.Rename("Forged by A");

        await using var asA = db.CreateContext(db.TenantA);
        asA.ProbeCustomers.Update(forged);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => asA.SaveChangesAsync(Ct));
        await AssertCustomerOfBUnchanged();
    }

    [Fact]
    public async Task Bulk_ExecuteUpdate_and_ExecuteDelete_are_filtered_by_tenant()
    {
        // Bulk operations skip SaveChanges (and so the interceptor) but are LINQ queries, so the
        // query filter still applies.
        await using var asA = db.CreateContext(db.TenantA);

        var updated = await asA.ProbeCustomers.Where(c => c.Id == db.CustomerOfB)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Name, "Bulk hijack"), Ct);
        var deleted = await asA.ProbeNotes.Where(n => n.ProbeCustomerId == db.CustomerOfB).ExecuteDeleteAsync(Ct);

        Assert.Equal(0, updated);
        Assert.Equal(0, deleted);
        await AssertCustomerOfBUnchanged();
    }

    [Fact]
    public async Task Another_tenants_Tenant_row_cannot_be_modified()
    {
        Tenant tenantB;
        await using (var asB = db.CreateContext(db.TenantB))
        {
            tenantB = await asB.Tenants.AsNoTracking().SingleAsync(Ct);
        }

        await using var asA = db.CreateContext(db.TenantA);
        asA.Tenants.Attach(tenantB);
        tenantB.ChangeAccentColor("#000000");

        await Assert.ThrowsAsync<TenantIsolationViolationException>(() => asA.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Another_tenants_api_key_cannot_be_revoked()
    {
        Assert.True(ApiKey.TryGetPrefix(db.ApiKeyOfB, out var prefixOfB));
        ApiKey keyOfB;
        await using (var asB = db.CreateContext(db.TenantB))
        {
            keyOfB = await asB.ApiKeys.AsNoTracking().SingleAsync(k => k.KeyPrefix == prefixOfB, Ct);
        }

        await using var asA = db.CreateContext(db.TenantA);
        asA.ApiKeys.Attach(keyOfB);
        keyOfB.Revoke(DateTime.UtcNow);

        await Assert.ThrowsAsync<TenantIsolationViolationException>(() => asA.SaveChangesAsync(Ct));

        await using var verify = db.CreateContext(db.TenantB);
        Assert.Null((await verify.ApiKeys.AsNoTracking().SingleAsync(k => k.KeyPrefix == prefixOfB, Ct)).RevokedAtUtc);
    }

    [Fact]
    public async Task The_same_phone_may_exist_at_two_tenants()
    {
        // Uniqueness is (TenantId, Phone), never global (BR-16). Both seeds use the same number.
        await using var asA = db.CreateContext(db.TenantA);
        await using var asB = db.CreateContext(db.TenantB);

        Assert.True(await asA.ProbeCustomers.AnyAsync(c => c.Phone == "+8801700000000", Ct));
        Assert.True(await asB.ProbeCustomers.AnyAsync(c => c.Phone == "+8801700000000", Ct));
    }

    private async Task<ProbeCustomer> LoadCustomerOfBDetached()
    {
        await using var asB = db.CreateContext(db.TenantB);
        return await asB.ProbeCustomers.AsNoTracking().SingleAsync(c => c.Id == db.CustomerOfB, Ct);
    }

    private async Task AssertCustomerOfBUnchanged()
    {
        await using var asB = db.CreateContext(db.TenantB);
        var row = await asB.ProbeCustomers.AsNoTracking().SingleAsync(c => c.Id == db.CustomerOfB, Ct);
        Assert.Equal("Bob (B)", row.Name);
        Assert.Equal(db.TenantB, row.TenantId);
        Assert.Equal(1, await asB.ProbeNotes.CountAsync(n => n.ProbeCustomerId == db.CustomerOfB, Ct));
    }

    private async Task AssertBHasNoCustomerNamed(string name)
    {
        await using var asB = db.CreateContext(db.TenantB);
        Assert.False(await asB.ProbeCustomers.AnyAsync(c => c.Name == name, Ct));
    }

    private static string UniquePhone() => "+1555" + Random.Shared.NextInt64(1_000_000, 9_999_999);
}
