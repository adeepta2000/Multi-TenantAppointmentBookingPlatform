using Microsoft.EntityFrameworkCore;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Application.Identity;
using Slotly.Domain.Identity;
using Slotly.Domain.Platform;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Identity;

/// <summary>
/// Creates a tenant's system roles and users, within the current tenant context. Tenant signup
/// (phase 2, FR-1.1) calls <see cref="ProvisionOwnerAsync"/>; tests and seeding use the rest.
/// </summary>
public sealed class TenantIdentityProvisioner(SlotlyDbContext db, ITenantContext tenantContext, IPasswordHasher hasher, TimeProvider clock)
{
    public async Task<IReadOnlyDictionary<string, Role>> EnsureSystemRolesAsync(CancellationToken ct)
    {
        _ = tenantContext.RequiredTenantId;
        var existing = await db.Roles.Include(r => r.Permissions).Where(r => r.IsSystem).ToListAsync(ct);

        foreach (var name in SystemRoles.PermissionsByRole.Keys.Where(n => existing.All(r => r.Name != n)))
        {
            var role = Role.CreateSystem(name, clock.GetUtcNow());
            db.Roles.Add(role);
            existing.Add(role);
        }

        await db.SaveChangesAsync(ct);
        return existing.ToDictionary(r => r.Name, StringComparer.Ordinal);
    }

    public async Task<TenantUser> ProvisionOwnerAsync(string email, string password, string firstName, string lastName, string? phone, CancellationToken ct)
    {
        var roles = await EnsureSystemRolesAsync(ct);
        return await AddUserAsync(email, password, firstName, lastName, phone, roles[SystemRoles.Owner], isOwner: true, staffMemberId: null, ct);
    }

    public async Task<TenantUser> AddUserAsync(
        string email,
        string password,
        string firstName,
        string lastName,
        string? phone,
        Role role,
        bool isOwner,
        long? staffMemberId,
        CancellationToken ct)
    {
        PasswordPolicy.Validate(password);
        var user = TenantUser.Create(email, hasher.Hash(password), firstName, lastName, phone, isOwner, clock.GetUtcNow());
        user.AssignRole(role);
        user.LinkStaffMember(staffMemberId);
        db.TenantUsers.Add(user);
        await db.SaveChangesAsync(ct);
        return user;
    }
}

/// <summary>Creates platform staff accounts. There is no self-service: platform users are provisioned out of band.</summary>
public sealed class PlatformUserProvisioner(SlotlyDbContext db, IPasswordHasher hasher, TimeProvider clock)
{
    public async Task<PlatformUser> CreateAsync(string email, string password, string displayName, PlatformRole role, CancellationToken ct)
    {
        PasswordPolicy.Validate(password);
        var user = PlatformUser.Create(email, hasher.Hash(password), displayName, role, clock.GetUtcNow());
        db.PlatformUsers.Add(user);
        await db.SaveChangesAsync(ct);
        return user;
    }
}
