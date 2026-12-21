namespace Slotly.Application.Abstractions.Tenancy;

/// <summary>Every resolution handle of one tenant: what must be evicted when its status or slug changes.</summary>
public sealed record TenantResolutionKeys(
    string PublicId,
    IReadOnlyCollection<string> Slugs,
    IReadOnlyCollection<string> CustomDomains,
    IReadOnlyCollection<string> ApiKeyPrefixes);

/// <summary>
/// Evicts cached tenant resolutions, so a suspension, cancellation, deletion or slug change takes effect on
/// the next request instead of when the cache entry expires. Eviction removes the shared (Redis) entry and
/// this instance's in-process copy; another API instance's in-process copy lives at most its local TTL.
/// </summary>
public interface ITenantResolutionCache
{
    Task EvictAsync(TenantResolutionKeys keys, CancellationToken cancellationToken);

    /// <summary>Evicts the cached "no such tenant" answer for a slug that has just been claimed.</summary>
    Task EvictSlugAsync(string slug, CancellationToken cancellationToken);
}
