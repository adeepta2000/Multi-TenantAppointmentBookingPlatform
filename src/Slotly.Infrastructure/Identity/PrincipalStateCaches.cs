using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Slotly.Domain.Platform;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Identity;

/// <summary>The per-request facts about a signed-in tenant user that a token does not (and should not) carry.</summary>
public sealed record TenantUserState(long Id, bool IsActive, long? StaffMemberId);

public sealed record PlatformUserState(long Id, bool IsActive, PlatformRole Role);

/// <summary>
/// Looks up the signed-in tenant user on every authenticated request, so a deactivated user loses
/// access within <see cref="Ttl"/> rather than when their access token expires, and so the FR-9.6 staff
/// scope uses the current staff link. Keys are TENANT-PREFIXED, and the factory runs under the
/// request's tenant filter, so an entry can only ever hold its own tenant's user.
/// </summary>
public sealed class TenantUserStateCache(HybridCache cache)
{
    public static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);

    private static readonly HybridCacheEntryOptions Options = new() { Expiration = Ttl, LocalCacheExpiration = TimeSpan.FromSeconds(10) };

    public static string Key(long tenantId, string userPublicId) => $"identity:v1:tenant-user:{tenantId}:{userPublicId}";

    public async ValueTask<TenantUserState?> GetAsync(long tenantId, string userPublicId, SlotlyDbContext db, CancellationToken ct)
    {
        var entry = await cache.GetOrCreateAsync(
            Key(tenantId, userPublicId),
            (db, userPublicId),
            static async (s, token) => new Entry(await s.db.TenantUsers.AsNoTracking()
                .Where(u => u.PublicId == s.userPublicId)
                .Select(u => new TenantUserState(u.Id, u.IsActive, u.StaffMemberId))
                .SingleOrDefaultAsync(token)),
            Options,
            cancellationToken: ct);
        return entry.State;
    }

    public ValueTask InvalidateAsync(long tenantId, string userPublicId, CancellationToken ct) =>
        cache.RemoveAsync(Key(tenantId, userPublicId), ct);

    public sealed record Entry(TenantUserState? State);
}

/// <summary>The platform-user counterpart of <see cref="TenantUserStateCache"/>. Platform users have no tenant.</summary>
public sealed class PlatformUserStateCache(HybridCache cache)
{
    private static readonly HybridCacheEntryOptions Options = new() { Expiration = TimeSpan.FromSeconds(30), LocalCacheExpiration = TimeSpan.FromSeconds(10) };

    public static string Key(string userPublicId) => $"identity:v1:platform-user:{userPublicId}";

    public async ValueTask<PlatformUserState?> GetAsync(string userPublicId, SlotlyDbContext db, CancellationToken ct)
    {
        var entry = await cache.GetOrCreateAsync(
            Key(userPublicId),
            (db, userPublicId),
            static async (s, token) => new Entry(await s.db.PlatformUsers.AsNoTracking()
                .Where(u => u.PublicId == s.userPublicId)
                .Select(u => new PlatformUserState(u.Id, u.IsActive, u.Role))
                .SingleOrDefaultAsync(token)),
            Options,
            cancellationToken: ct);
        return entry.State;
    }

    public sealed record Entry(PlatformUserState? State);
}
