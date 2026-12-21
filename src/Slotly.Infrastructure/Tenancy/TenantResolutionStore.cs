using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Domain.Tenancy;
using Slotly.Infrastructure.Persistence;
using Slotly.Infrastructure.Persistence.TenantIsolation;

namespace Slotly.Infrastructure.Tenancy;

/// <summary>An API key's resolution data. Cached by key prefix; the secret itself is never cached.</summary>
public sealed record ApiKeyRecord(ResolvedTenant Tenant, byte[] KeyHash, DateTime? ExpiresAtUtc, DateTime? RevokedAtUtc);

/// <summary>The database side of tenant resolution. Called only on a cache miss.</summary>
public interface ITenantResolutionStore
{
    Task<ResolvedTenant?> FindByCustomDomainAsync(string host, CancellationToken cancellationToken);

    Task<ResolvedTenant?> FindBySlugAsync(string slug, CancellationToken cancellationToken);

    Task<ApiKeyRecord?> FindApiKeyAsync(string keyPrefix, CancellationToken cancellationToken);

    Task<ResolvedTenant?> FindByPublicIdAsync(string tenantPublicId, CancellationToken cancellationToken);

    /// <summary>
    /// Whether any tenant, DELETED ones included, holds the slug. Signup and slug changes use it; a deleted
    /// tenant keeps its slug as a tombstone so nobody can claim a former business's address.
    /// </summary>
    Task<bool> SlugExistsAsync(string slug, CancellationToken cancellationToken);
}

/// <summary>
/// The tenant-resolution queries. SECURITY-SENSITIVE: this file is on the IgnoreQueryFilters allow-list
/// (IgnoreQueryFiltersUsageTests), because resolution must find a tenant before any tenant is known.
/// <para>Rules that keep that safe, and that any change here must preserve:</para>
/// <list type="bullet">
/// <item>Only the named tenant filter is ignored (<see cref="TenantIsolationModelConvention.FilterKey"/>);
/// any other filter, such as a future soft-delete filter, stays on.</item>
/// <item>Every query is keyed by a platform-unique handle (verified domain, slug, key prefix, tenant
/// public id) and returns at most one tenant.</item>
/// <item>Every query projects to <see cref="ResolvedTenant"/> / <see cref="ApiKeyRecord"/>: no tenant data
/// (names, contacts, customers) ever leaves this class.</item>
/// <item>Queries run in their own DI scope with NO tenant set, so the request's DbContext is never built
/// before its tenant is resolved (which would bind it to the platform connection, see
/// ITenantConnectionResolver).</item>
/// </list>
/// </summary>
public sealed class TenantResolutionStore(IServiceScopeFactory scopes) : ITenantResolutionStore
{
    private static readonly string[] TenantFilterOnly = [TenantIsolationModelConvention.FilterKey];

    public Task<ResolvedTenant?> FindByCustomDomainAsync(string host, CancellationToken cancellationToken) =>
        RunAsPlatformAsync(db =>
            (from d in db.TenantDomains.IgnoreQueryFilters(TenantFilterOnly)
             where d.Domain == host && d.IsVerified
             join t in LiveTenants(db) on d.TenantId equals t.Id
             select new ResolvedTenant(t.Id, t.PublicId, t.PlanId, t.Status))
            .FirstOrDefaultAsync(cancellationToken));

    public Task<ResolvedTenant?> FindBySlugAsync(string slug, CancellationToken cancellationToken) =>
        RunAsPlatformAsync(db =>
            LiveTenants(db)
                .Where(t => t.Slug == slug)
                .Select(t => new ResolvedTenant(t.Id, t.PublicId, t.PlanId, t.Status))
                .FirstOrDefaultAsync(cancellationToken));

    public Task<ApiKeyRecord?> FindApiKeyAsync(string keyPrefix, CancellationToken cancellationToken) =>
        RunAsPlatformAsync(db =>
            (from k in db.ApiKeys.IgnoreQueryFilters(TenantFilterOnly)
             where k.KeyPrefix == keyPrefix
             join t in LiveTenants(db) on k.TenantId equals t.Id
             select new ApiKeyRecord(
                 new ResolvedTenant(t.Id, t.PublicId, t.PlanId, t.Status),
                 k.KeyHash,
                 k.ExpiresAtUtc,
                 k.RevokedAtUtc))
            .FirstOrDefaultAsync(cancellationToken));

    public Task<ResolvedTenant?> FindByPublicIdAsync(string tenantPublicId, CancellationToken cancellationToken) =>
        RunAsPlatformAsync(db =>
            LiveTenants(db)
                .Where(t => t.PublicId == tenantPublicId)
                .Select(t => new ResolvedTenant(t.Id, t.PublicId, t.PlanId, t.Status))
                .FirstOrDefaultAsync(cancellationToken));

    // Keyed by the platform-unique slug and returns a bool: no tenant data leaves (constraints above).
    public Task<bool> SlugExistsAsync(string slug, CancellationToken cancellationToken) =>
        RunAsPlatformAsync(db =>
            db.Tenants.IgnoreQueryFilters(TenantFilterOnly).AsNoTracking().AnyAsync(t => t.Slug == slug, cancellationToken));

    private static IQueryable<Tenant> LiveTenants(SlotlyDbContext db) =>
        db.Tenants.IgnoreQueryFilters(TenantFilterOnly).AsNoTracking().Where(t => t.Status != TenantStatus.Deleted);

    private async Task<T> RunAsPlatformAsync<T>(Func<SlotlyDbContext, Task<T>> query)
    {
        await using var scope = scopes.CreateAsyncScope();

        if (scope.ServiceProvider.GetRequiredService<ITenantContext>().IsResolved)
        {
            throw new InvalidOperationException("Tenant resolution queries must run in a scope with no tenant set.");
        }

        var db = scope.ServiceProvider.GetRequiredService<SlotlyDbContext>();
        return await query(db);
    }
}
