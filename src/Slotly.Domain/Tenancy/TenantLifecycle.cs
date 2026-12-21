using Slotly.Domain.Common;

namespace Slotly.Domain.Tenancy;

/// <summary>
/// The tenant lifecycle (FR-1.6): <c>Trial → Active → PastDue → Suspended → Cancelled → Deleted</c>, and
/// what each status allows. The rules live here, once, so the booking page, the dashboard write guard and
/// the lifecycle service cannot disagree about them.
/// <list type="bullet">
/// <item><b>Trial, Active, PastDue</b>: everything works. PastDue is the dunning grace period (FR-2.5),
/// so the business keeps trading while it pays.</item>
/// <item><b>Suspended</b>: the booking page shows a friendly closed message and the dashboard is
/// read-only. ALL data is preserved and stays readable to the owner (BR-13).</item>
/// <item><b>Cancelled</b>: as Suspended. Hard deletion becomes possible <see cref="DeletionGracePeriod"/>
/// after cancellation, and only behind a typed confirmation (FR-1.7).</item>
/// <item><b>Deleted</b>: terminal. The tenant no longer resolves; its data has been purged.</item>
/// </list>
/// </summary>
public static class TenantLifecycle
{
    /// <summary>FR-1.7: a cancelled tenant can be hard-deleted only this long after it cancelled.</summary>
    public static readonly TimeSpan DeletionGracePeriod = TimeSpan.FromDays(30);

    private static readonly Dictionary<TenantStatus, TenantStatus[]> Allowed = new()
    {
        [TenantStatus.Trial] = [TenantStatus.Active, TenantStatus.Suspended, TenantStatus.Cancelled],
        [TenantStatus.Active] = [TenantStatus.PastDue, TenantStatus.Suspended, TenantStatus.Cancelled],
        [TenantStatus.PastDue] = [TenantStatus.Active, TenantStatus.Suspended, TenantStatus.Cancelled],
        [TenantStatus.Suspended] = [TenantStatus.Active, TenantStatus.Cancelled],
        [TenantStatus.Cancelled] = [TenantStatus.Trial, TenantStatus.Active, TenantStatus.Deleted],
        [TenantStatus.Deleted] = [],
    };

    public static bool CanTransition(TenantStatus from, TenantStatus to) =>
        Allowed.TryGetValue(from, out var targets) && targets.Contains(to);

    public static void EnsureCanTransition(TenantStatus from, TenantStatus to)
    {
        if (!CanTransition(from, to))
        {
            throw new DomainException("tenant.invalid_transition", $"A tenant cannot move from {from} to {to}.");
        }
    }

    /// <summary>The public booking page takes bookings (BR-13: a suspended page shows a closed message).</summary>
    public static bool AcceptsPublicBookings(TenantStatus status) =>
        status is TenantStatus.Trial or TenantStatus.Active or TenantStatus.PastDue;

    /// <summary>The dashboard may change data. Reads are always allowed while the tenant exists.</summary>
    public static bool AllowsDashboardWrites(TenantStatus status) =>
        status is TenantStatus.Trial or TenantStatus.Active or TenantStatus.PastDue;

    /// <summary>The owner may sign in and read their data. Everything short of hard deletion preserves it.</summary>
    public static bool AllowsOwnerReads(TenantStatus status) => status is not TenantStatus.Deleted;
}
