using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Slotly.Application.Abstractions.Storage;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Application.Tenancy;
using Slotly.Domain.Tenancy;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Tenancy;

/// <summary>
/// Moves the CURRENT tenant through its lifecycle (FR-1.6, FR-1.7) and makes the change take effect at
/// once: each transition evicts the tenant's cached resolutions, so the booking page and the dashboard
/// write guard see the new status on the next request instead of up to a cache TTL later.
/// <para>
/// Suspension and cancellation touch no data (BR-13). Hard deletion purges every tenant row
/// (<see cref="TenantDataPurger"/>) and scrubs the tenant row, in one transaction, and only once the rules in
/// <see cref="Tenant.EnsureCanBeHardDeleted"/> are met.
/// </para>
/// </summary>
public sealed partial class TenantLifecycleService(
    SlotlyDbContext db,
    ITenantContext tenantContext,
    TenantDataPurger purger,
    ITenantResolutionCache resolutionCache,
    IBrandingAssetStore assets,
    TimeProvider clock,
    ILogger<TenantLifecycleService> logger)
{
    /// <summary>True when the tenant user is this tenant's owner (read fresh, never from a token).</summary>
    public Task<bool> IsOwnerAsync(long tenantUserId, CancellationToken ct) =>
        db.TenantUsers.AsNoTracking().AnyAsync(u => u.Id == tenantUserId && u.IsOwner && u.IsActive, ct);

    public Task<TenantSettingsDto> CancelAsync(CancellationToken ct) =>
        TransitionAsync(t => t.Cancel(Now), "cancelled", ct);

    public Task<TenantSettingsDto> ReactivateAsync(CancellationToken ct) =>
        TransitionAsync(t => t.Reactivate(Now), "reactivated", ct);

    /// <summary>Platform action (or, in phase 9, dunning): closes the booking page, freezes dashboard writes.</summary>
    public Task<TenantSettingsDto> SuspendAsync(CancellationToken ct) =>
        TransitionAsync(t => t.Suspend(Now), "suspended", ct);

    /// <summary>Platform action (or, in phase 9, a recovered payment): back to Active.</summary>
    public Task<TenantSettingsDto> ReinstateAsync(CancellationToken ct) =>
        TransitionAsync(t => t.Activate(), "reinstated", ct);

    /// <summary>
    /// FR-1.7 hard deletion. Irreversible: every tenant-scoped row is deleted, branding files are removed and
    /// the tenant row is reduced to a scrubbed tombstone with status Deleted, after which it stops resolving.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, int>> HardDeleteAsync(string? typedConfirmation, CancellationToken ct)
    {
        var tenant = await LoadAsync(ct);
        var now = Now;

        // Check every rule BEFORE touching anything.
        tenant.EnsureCanBeHardDeleted(now, typedConfirmation);
        var keys = await ResolutionKeysAsync(tenant, ct);

        IReadOnlyDictionary<string, int> purged;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            purged = await purger.PurgeAsync(ct);
            tenant.MarkHardDeleted(now, typedConfirmation);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        await assets.DeleteAllAsync(tenant.PublicId, ct);
        await resolutionCache.EvictAsync(keys, ct);
        LogHardDeleted(logger, tenant.PublicId, purged.Values.Sum());
        return purged;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private async Task<TenantSettingsDto> TransitionAsync(Action<Tenant> transition, string what, CancellationToken ct)
    {
        var tenant = await LoadAsync(ct);
        var from = tenant.Status;
        transition(tenant);
        await db.SaveChangesAsync(ct);
        await resolutionCache.EvictAsync(await ResolutionKeysAsync(tenant, ct), ct);
        LogTransition(logger, tenant.PublicId, what, from, tenant.Status);

        return new TenantSettingsDto(
            tenant.TimeZoneId, tenant.CurrencyCode, tenant.Locale, tenant.WeekStartsOn, tenant.TimeFormat, tenant.DateFormat,
            tenant.Slug, tenant.IsSlugChangeable(Now), tenant.SlugChangeableUntilUtc, tenant.Status, tenant.TrialEndsAtUtc,
            tenant.CancelledAtUtc, tenant.DeletionAvailableFromUtc);
    }

    private async Task<Tenant> LoadAsync(CancellationToken ct)
    {
        _ = tenantContext.RequiredTenantId;
        return await db.Tenants.SingleOrDefaultAsync(ct) ?? throw new TenantNotResolvedException();
    }

    /// <summary>Every handle the tenant resolves by; read under the tenant filter (its own rows only).</summary>
    private async Task<TenantResolutionKeys> ResolutionKeysAsync(Tenant tenant, CancellationToken ct) => new(
        tenant.PublicId,
        [tenant.Slug],
        await db.TenantDomains.AsNoTracking().Select(d => d.Domain).ToListAsync(ct),
        await db.ApiKeys.AsNoTracking().Select(k => k.KeyPrefix).ToListAsync(ct));

    [LoggerMessage(EventId = 3110, Level = LogLevel.Warning, Message = "Tenant {TenantPublicId} {What}: {From} -> {To}.")]
    private static partial void LogTransition(ILogger logger, string tenantPublicId, string what, TenantStatus from, TenantStatus to);

    [LoggerMessage(EventId = 3111, Level = LogLevel.Warning, Message = "Tenant {TenantPublicId} HARD-DELETED: {RowCount} tenant rows purged.")]
    private static partial void LogHardDeleted(ILogger logger, string tenantPublicId, int rowCount);
}
