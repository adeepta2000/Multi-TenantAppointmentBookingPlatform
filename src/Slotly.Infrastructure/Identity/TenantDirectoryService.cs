using Microsoft.EntityFrameworkCore;
using Slotly.Application.Abstractions.Identity;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Application.Common;
using Slotly.Domain.Common;
using Slotly.Domain.Identity;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Identity;

public sealed record TeamMemberView(
    string Id,
    string Email,
    string FirstName,
    string LastName,
    bool IsOwner,
    bool IsActive,
    DateTime? LastLoginUtc,
    IReadOnlyList<string> Roles);

public sealed record RoleView(string Id, string Name, string? Description, bool IsSystem, IReadOnlyList<string> Permissions);

public sealed record InvitationIssued(string Id, string Email, string RoleId, DateTime ExpiresAtUtc, string Token);

/// <summary>
/// The tenant's team: users, roles and invitations. Runs entirely under the tenant query filter: an id
/// from another tenant is simply not found.
/// <para>
/// NO ESCALATION: a caller can only grant (by creating a role, or by inviting someone into one)
/// permissions they hold themselves. Without that rule an Admin, who lacks billing.manage, could invite
/// a second account as Owner.
/// </para>
/// </summary>
public sealed class TenantDirectoryService(
    SlotlyDbContext db,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    TenantAuthService auth,
    TenantUserStateCache userCache,
    TimeProvider clock)
{
    public async Task<IReadOnlyList<TeamMemberView>> ListUsersAsync(CancellationToken ct)
    {
        var users = await db.WithRoles().AsNoTracking().OrderBy(u => u.LastName).ThenBy(u => u.FirstName).ToListAsync(ct);
        return users.Select(u => new TeamMemberView(
                u.PublicId, u.Email, u.FirstName, u.LastName, u.IsOwner, u.IsActive, u.LastLoginUtc,
                u.Roles.Select(r => r.Role.Name).Order(StringComparer.Ordinal).ToList()))
            .ToList();
    }

    public async Task<Result<bool>> DeactivateUserAsync(string userPublicId, CancellationToken ct)
    {
        var user = await db.TenantUsers.SingleOrDefaultAsync(u => u.PublicId == userPublicId, ct);
        if (user is null)
        {
            return Result<bool>.NotFound();
        }

        if (user.Id == currentUser.TenantUserId)
        {
            return Result<bool>.Conflict("user.self_deactivate", "You cannot deactivate your own account.");
        }

        user.Deactivate();
        await db.SaveChangesAsync(ct);

        await auth.RevokeAllForUserAsync(user.Id, RefreshTokenRevocationReasons.UserDeactivated, ct);
        await userCache.InvalidateAsync(tenantContext.RequiredTenantId, user.PublicId, ct);
        return Result<bool>.Ok(true);
    }

    public async Task<IReadOnlyList<RoleView>> ListRolesAsync(CancellationToken ct)
    {
        var roles = await db.Roles.AsNoTracking().Include(r => r.Permissions)
            .OrderByDescending(r => r.IsSystem).ThenBy(r => r.Name)
            .ToListAsync(ct);
        return roles.Select(ToView).ToList();
    }

    public async Task<Result<RoleView>> CreateRoleAsync(string? name, string? description, IReadOnlyCollection<string>? permissions, CancellationToken ct)
    {
        var keys = permissions ?? [];
        if (Escalates(keys) is { } missing)
        {
            return Result<RoleView>.Invalid("role.exceeds_your_permissions", $"You cannot grant permissions you do not hold: {missing}.");
        }

        var role = Role.CreateCustom(name!, description, keys, clock.GetUtcNow());
        db.Roles.Add(role);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (TenantAuthService.IsUniqueViolation(ex))
        {
            return Result<RoleView>.Conflict("role.name_taken", $"A role named '{role.Name}' already exists.");
        }

        return Result<RoleView>.Ok(ToView(role));
    }

    public async Task<Result<bool>> DeleteRoleAsync(string rolePublicId, CancellationToken ct)
    {
        var role = await db.Roles.SingleOrDefaultAsync(r => r.PublicId == rolePublicId, ct);
        if (role is null)
        {
            return Result<bool>.NotFound();
        }

        role.EnsureDeletable();
        if (await db.TenantUserRoles.AnyAsync(r => r.RoleId == role.Id, ct))
        {
            return Result<bool>.Conflict("role.in_use", $"The role '{role.Name}' is assigned to team members. Reassign them first.");
        }

        db.Roles.Remove(role);
        await db.SaveChangesAsync(ct);
        return Result<bool>.Ok(true);
    }

    public async Task<Result<InvitationIssued>> InviteAsync(string tenantPublicId, string? email, string? rolePublicId, CancellationToken ct)
    {
        var normalized = EmailAddress.Normalize(email, "invitation.email");
        var role = rolePublicId is null ? null : await db.Roles.Include(r => r.Permissions).SingleOrDefaultAsync(r => r.PublicId == rolePublicId, ct);
        if (role is null)
        {
            return Result<InvitationIssued>.NotFound();
        }

        if (role.Name == SystemRoles.Owner && role.IsSystem)
        {
            return Result<InvitationIssued>.Invalid("invitation.owner_role", "Ownership is transferred, not granted by invitation.");
        }

        if (Escalates(role.PermissionKeys.ToList()) is { } missing)
        {
            return Result<InvitationIssued>.Invalid("role.exceeds_your_permissions", $"You cannot invite someone into a role with permissions you do not hold: {missing}.");
        }

        if (await db.TenantUsers.AnyAsync(u => u.Email == normalized, ct))
        {
            return Result<InvitationIssued>.Conflict("user.email_taken", "This business already has a team member with this email address.");
        }

        // A new invitation supersedes any open one for the same email.
        var now = clock.GetUtcNow();
        var open = await db.TenantInvitations.Where(i => i.Email == normalized && i.AcceptedAtUtc == null && i.RevokedAtUtc == null).ToListAsync(ct);
        open.ForEach(i => i.Revoke(now.UtcDateTime));
        if (open.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        var invitedBy = currentUser.Impersonation is null ? currentUser.TenantUserId : null;
        var (invitation, token) = TenantInvitation.Issue(tenantPublicId, normalized, role, invitedBy, now);
        db.TenantInvitations.Add(invitation);
        await db.SaveChangesAsync(ct);

        return Result<InvitationIssued>.Ok(new InvitationIssued(invitation.PublicId, invitation.Email, role.PublicId, invitation.ExpiresAtUtc, token));
    }

    /// <summary>The first permission in <paramref name="keys"/> the caller does not hold, or null.</summary>
    private string? Escalates(IEnumerable<string> keys) =>
        keys.Select(k => k?.Trim() ?? string.Empty).FirstOrDefault(k => !currentUser.HasPermission(k));

    private static RoleView ToView(Role role) =>
        new(role.PublicId, role.Name, role.Description, role.IsSystem, role.PermissionKeys.Order(StringComparer.Ordinal).ToList());
}
