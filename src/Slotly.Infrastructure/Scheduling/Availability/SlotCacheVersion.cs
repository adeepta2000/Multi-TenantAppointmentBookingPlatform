using System.Text;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Slotly.Shared.Ids;

namespace Slotly.Infrastructure.Scheduling.Availability;

/// <summary>
/// The current version of one tenant's cached slots. It is part of every slot key, so replacing it invalidates all
/// of them at once: the old keys can no longer be reached and expire on their own.
/// <para>
/// Why a version and not deleting keys. One change reaches further than its own (staff, date) keys: a booking takes a
/// room away from colleagues, and a person's time at one location takes it away at another. And deleting loses a race:
/// a request that read the old rows just before the change would write its stale slots back just after the delete.
/// Here that request writes them under the version it started with, which nobody reads any more.
/// </para>
/// <para>
/// Kept in Redis only, never in process memory, so every API instance sees a change at once.
/// </para>
/// </summary>
public sealed partial class SlotCacheVersion(IDistributedCache cache, TimeProvider clock, ILogger<SlotCacheVersion> logger)
{
    /// <summary>What a tenant without a version uses.</summary>
    private const string Initial = "0";

    // Much longer than any slot lives, so when a version lapses nothing stored under the initial one is left.
    private static readonly DistributedCacheEntryOptions Options = new() { AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1) };

    public static string Key(long tenantId) => $"availability:v1:{tenantId}:version";

    /// <summary>Null = Redis does not answer: compute without the cache rather than risk serving a stale slot.</summary>
    public async Task<string?> GetAsync(long tenantId, CancellationToken ct)
    {
        try
        {
            return await cache.GetAsync(Key(tenantId), ct) is { } value ? Encoding.ASCII.GetString(value) : Initial;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogUnreadable(logger, ex, tenantId);
            return null;
        }
    }

    /// <summary>
    /// Invalidates every cached slot of the tenant. Never throws: the change it follows is already committed, and
    /// failing the request would report it as not saved. The cost of a miss is slots up to one TTL old, which
    /// booking creation checks again anyway (BR-03).
    /// </summary>
    public async Task RenewAsync(long tenantId)
    {
        try
        {
            await cache.SetAsync(Key(tenantId), Encoding.ASCII.GetBytes(PublicIds.NewUlid(clock.GetUtcNow())), Options, CancellationToken.None);
        }
        catch (Exception ex)
        {
            LogNotRenewed(logger, ex, tenantId);
        }
    }

    [LoggerMessage(EventId = 4101, Level = LogLevel.Warning, Message = "Slot cache unavailable for tenant {TenantId}: computing without it.")]
    private static partial void LogUnreadable(ILogger logger, Exception ex, long tenantId);

    [LoggerMessage(EventId = 4102, Level = LogLevel.Error, Message = "Slot cache of tenant {TenantId} was NOT invalidated. Slots may be stale for up to 5 minutes.")]
    private static partial void LogNotRenewed(ILogger logger, Exception ex, long tenantId);
}
