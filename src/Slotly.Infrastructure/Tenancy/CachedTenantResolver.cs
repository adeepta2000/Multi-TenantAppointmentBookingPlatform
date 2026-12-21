using Microsoft.Extensions.Caching.Hybrid;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Domain.Tenancy;
using Slotly.Shared.Ids;

namespace Slotly.Infrastructure.Tenancy;

/// <summary>
/// <see cref="ITenantResolver"/> over <see cref="HybridCache"/>: an in-process L1 in front of Redis (L2,
/// when <c>ConnectionStrings:Redis</c> is configured). A warm request is served from memory or Redis and
/// never touches the database; concurrent misses for one key are collapsed into a single query.
/// <para>
/// TTLs are deliberately short: a removed domain, a deleted tenant or a revoked key stops resolving
/// within <see cref="DistributedTtl"/> even without explicit invalidation. Misses (unknown host, unknown
/// key) are cached too, so a flood of random subdomains cannot turn into a flood of queries.
/// </para>
/// </summary>
public sealed class CachedTenantResolver(HybridCache cache, ITenantResolutionStore store, TimeProvider clock) : ITenantResolver, ITenantResolutionCache
{
    public static readonly TimeSpan DistributedTtl = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan LocalTtl = TimeSpan.FromSeconds(15);

    private const string Prefix = "tenant-resolution:v1:";

    private static readonly HybridCacheEntryOptions EntryOptions = new()
    {
        Expiration = DistributedTtl,
        LocalCacheExpiration = LocalTtl,
    };

    public async ValueTask<ResolvedTenant?> ResolveByCustomDomainAsync(string host, CancellationToken cancellationToken)
    {
        var entry = await cache.GetOrCreateAsync(
            Prefix + "domain:" + host,
            (store, host),
            static async (s, ct) => new CachedTenant(await s.store.FindByCustomDomainAsync(s.host, ct)),
            EntryOptions,
            cancellationToken: cancellationToken);
        return entry.Tenant;
    }

    public async ValueTask<ResolvedTenant?> ResolveBySlugAsync(string slug, CancellationToken cancellationToken)
    {
        var entry = await cache.GetOrCreateAsync(
            Prefix + "slug:" + slug,
            (store, slug),
            static async (s, ct) => new CachedTenant(await s.store.FindBySlugAsync(s.slug, ct)),
            EntryOptions,
            cancellationToken: cancellationToken);
        return entry.Tenant;
    }

    public async ValueTask<ResolvedTenant?> ResolveByApiKeyAsync(string presentedKey, CancellationToken cancellationToken)
    {
        // Malformed keys never reach the cache or the database.
        if (!ApiKey.TryGetPrefix(presentedKey, out var keyPrefix))
        {
            return null;
        }

        // Keyed by the public prefix only: the secret is never part of a cache key or value.
        var entry = await cache.GetOrCreateAsync(
            Prefix + "apikey:" + keyPrefix,
            (store, keyPrefix),
            static async (s, ct) => new CachedApiKey(await s.store.FindApiKeyAsync(s.keyPrefix, ct)),
            EntryOptions,
            cancellationToken: cancellationToken);

        return entry.Key is { } key
               && ApiKey.Verify(presentedKey, key.KeyHash, key.ExpiresAtUtc, key.RevokedAtUtc, clock.GetUtcNow().UtcDateTime)
            ? key.Tenant
            : null;
    }

    public async ValueTask<ResolvedTenant?> ResolveByPublicIdAsync(string tenantPublicId, CancellationToken cancellationToken)
    {
        if (!PublicIds.IsValid(tenantPublicId))
        {
            return null;
        }

        var entry = await cache.GetOrCreateAsync(
            Prefix + "public-id:" + tenantPublicId,
            (store, tenantPublicId),
            static async (s, ct) => new CachedTenant(await s.store.FindByPublicIdAsync(s.tenantPublicId, ct)),
            EntryOptions,
            cancellationToken: cancellationToken);
        return entry.Tenant;
    }

    public async Task EvictAsync(TenantResolutionKeys keys, CancellationToken cancellationToken)
    {
        var cacheKeys = new List<string> { Prefix + "public-id:" + keys.PublicId };
        cacheKeys.AddRange(keys.Slugs.Select(s => Prefix + "slug:" + s));
        cacheKeys.AddRange(keys.CustomDomains.Select(d => Prefix + "domain:" + d));
        cacheKeys.AddRange(keys.ApiKeyPrefixes.Select(k => Prefix + "apikey:" + k));
        await cache.RemoveAsync(cacheKeys, cancellationToken);
    }

    public async Task EvictSlugAsync(string slug, CancellationToken cancellationToken) =>
        await cache.RemoveAsync(Prefix + "slug:" + slug, cancellationToken);

    // Wrappers make "looked up, not found" an explicit, cacheable value.
    public sealed record CachedTenant(ResolvedTenant? Tenant);

    public sealed record CachedApiKey(ApiKeyRecord? Key);
}
