using Slotly.Application.Abstractions.Identity;
using Slotly.Domain.Identity;
using Slotly.Domain.Scheduling;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Scheduling;

/// <summary>
/// Which staff members the caller may see (FR-9.6), applied ON TOP of the tenant filter: everyone for those
/// who manage staff or see every calendar, themselves for the Staff role, nobody otherwise. A staff member
/// outside that scope is not found (404), like one of another tenant.
/// </summary>
public sealed class StaffAccess(SlotlyDbContext db, ICurrentUser user)
{
    public bool CanManage => user.HasPermission(Permissions.StaffManage);

    public bool IsSelf(StaffMember staff) => user.StaffMemberId == staff.Id;

    public IQueryable<StaffMember> Visible()
    {
        var scope = CanManage ? StaffScope.All : user.ScopeFor(Permissions.CalendarViewAll, Permissions.CalendarViewOwn);
        return scope.Kind switch
        {
            StaffScopeKind.All => db.StaffMembers,
            StaffScopeKind.Own => db.StaffMembers.Where(s => s.Id == scope.StaffMemberId),
            _ => db.StaffMembers.Where(s => false),
        };
    }

    /// <summary>Who a decision is attributed to. Never the impersonated user: that action is in the platform audit log.</summary>
    public long? ActingUserId => user.Impersonation is null ? user.TenantUserId : null;
}
