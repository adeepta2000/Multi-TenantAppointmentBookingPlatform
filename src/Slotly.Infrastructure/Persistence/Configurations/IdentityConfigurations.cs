using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Slotly.Domain.Common;
using Slotly.Domain.Identity;
using Slotly.Domain.Scheduling;
using Slotly.Shared.Ids;

namespace Slotly.Infrastructure.Persistence.Configurations;

// Tenant identity. TenantIsolationModelConvention adds the query filter, the Tenants foreign key and the
// TenantId concurrency token to every ITenantEntity here; these configurations add the rest.
//
// Join rows (user-role, role-permission grants, invitations, refresh tokens) reference their tenant
// principals through COMPOSITE foreign keys (TenantId, ...Id) onto an alternate key (TenantId, Id). The
// database itself then refuses a row that links two tenants, e.g. Tenant A's user holding Tenant B's role,
// even if every application-level check were bypassed.

internal sealed class PermissionConfiguration : IEntityTypeConfiguration<Permission>
{
    private static readonly DateTime SeededAtUtc = new(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);

    public void Configure(EntityTypeBuilder<Permission> b)
    {
        b.ToTable("Permissions");
        b.HasKey(p => p.Id);
        b.Property(p => p.Id).ValueGeneratedNever(); // catalog ids are fixed in code
        b.Property(p => p.Key).HasMaxLength(Permissions.MaxKeyLength).IsUnicode(false).IsRequired();
        b.HasIndex(p => p.Key).IsUnique();
        b.Property(p => p.Description).HasMaxLength(200).IsRequired();

        b.HasData(Permissions.All.Select(p => new
        {
            p.Id,
            p.Key,
            p.Description,
            CreatedAtUtc = SeededAtUtc,
        }));
    }
}

internal sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> b)
    {
        b.ToTable("Roles");
        b.HasKey(r => r.Id);
        b.HasAlternateKey(r => new { r.TenantId, r.Id });

        b.Property(r => r.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(r => r.PublicId).IsUnique();
        b.Property(r => r.Name).HasMaxLength(Role.MaxNameLength).IsRequired();
        b.Property(r => r.Description).HasMaxLength(Role.MaxDescriptionLength);
        b.Property(r => r.RowVersion).IsRowVersion();

        // Role names are unique per tenant, never globally: every tenant has its own "Staff".
        b.HasIndex(r => new { r.TenantId, r.Name }).IsUnique();

        b.HasMany(r => r.Permissions).WithOne()
            .HasForeignKey(p => new { p.TenantId, p.RoleId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.Navigation(r => r.Permissions).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> b)
    {
        b.ToTable("RolePermissions");
        b.HasKey(p => p.Id);
        b.HasIndex(p => new { p.TenantId, p.RoleId, p.PermissionId }).IsUnique();
        b.HasOne<Permission>().WithMany().HasForeignKey(p => p.PermissionId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TenantUserConfiguration : IEntityTypeConfiguration<TenantUser>
{
    public void Configure(EntityTypeBuilder<TenantUser> b)
    {
        b.ToTable("TenantUsers");
        b.HasKey(u => u.Id);
        b.HasAlternateKey(u => new { u.TenantId, u.Id });

        b.Property(u => u.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(u => u.PublicId).IsUnique();

        // UNIQUE PER TENANT, NEVER GLOBALLY. The same person may hold accounts at two tenants; a global
        // unique index on Email would break that. An architecture test asserts this index's shape.
        b.Property(u => u.Email).HasMaxLength(EmailAddress.MaxLength).IsRequired();
        b.HasIndex(u => new { u.TenantId, u.Email }).IsUnique();

        b.Property(u => u.PasswordHash).HasMaxLength(TenantUser.MaxPasswordHashLength).IsUnicode(false).IsRequired();
        b.Property(u => u.FirstName).HasMaxLength(TenantUser.MaxNameLength).IsRequired();
        b.Property(u => u.LastName).HasMaxLength(TenantUser.MaxNameLength).IsRequired();
        b.Property(u => u.Phone).HasMaxLength(TenantUser.MaxPhoneLength);
        b.Property(u => u.RowVersion).IsRowVersion();

        // "Whose login is this staff member?" (FR-9.6 scoping): at most one. The link is optional (FR-3.4),
        // and the composite key means a login can only ever point at its own tenant's staff.
        b.HasIndex(u => new { u.TenantId, u.StaffMemberId }).IsUnique().HasFilter("[StaffMemberId] IS NOT NULL");
        b.HasOne<StaffMember>().WithMany()
            .HasForeignKey(u => new { u.TenantId, u.StaffMemberId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasMany(u => u.Roles).WithOne()
            .HasForeignKey(r => new { r.TenantId, r.TenantUserId })
            .HasPrincipalKey(u => new { u.TenantId, u.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.Navigation(u => u.Roles).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class TenantUserRoleConfiguration : IEntityTypeConfiguration<TenantUserRole>
{
    public void Configure(EntityTypeBuilder<TenantUserRole> b)
    {
        b.ToTable("TenantUserRoles");
        b.HasKey(r => r.Id);
        b.HasIndex(r => new { r.TenantId, r.TenantUserId, r.RoleId }).IsUnique();
        b.HasIndex(r => new { r.TenantId, r.RoleId });

        b.HasOne(r => r.Role).WithMany()
            .HasForeignKey(r => new { r.TenantId, r.RoleId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id })
            .OnDelete(DeleteBehavior.Restrict); // a role in use cannot be deleted out from under its users
    }
}

internal sealed class TenantInvitationConfiguration : IEntityTypeConfiguration<TenantInvitation>
{
    public void Configure(EntityTypeBuilder<TenantInvitation> b)
    {
        b.ToTable("TenantInvitations");
        b.HasKey(i => i.Id);

        b.Property(i => i.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(i => i.PublicId).IsUnique();
        b.Property(i => i.Email).HasMaxLength(EmailAddress.MaxLength).IsRequired();

        // Only the hash is stored. Looked up within the tenant the token names.
        b.Property(i => i.TokenHash).HasMaxLength(TenantScopedToken.HashLength).IsFixedLength().IsRequired();
        b.HasIndex(i => new { i.TenantId, i.TokenHash }).IsUnique();

        // At most one open invitation per email per tenant.
        b.HasIndex(i => new { i.TenantId, i.Email }).IsUnique()
            .HasFilter("[AcceptedAtUtc] IS NULL AND [RevokedAtUtc] IS NULL")
            .HasDatabaseName("IX_TenantInvitations_TenantId_Email_Open");

        b.HasOne(i => i.Role).WithMany()
            .HasForeignKey(i => new { i.TenantId, i.RoleId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> b)
    {
        b.ToTable("RefreshTokens");
        b.HasKey(t => t.Id);

        b.Property(t => t.TokenHash).HasMaxLength(TenantScopedToken.HashLength).IsFixedLength().IsRequired();
        b.HasIndex(t => new { t.TenantId, t.TokenHash }).IsUnique();
        b.HasIndex(t => new { t.TenantId, t.FamilyId });

        b.Property(t => t.RevokedReason).HasMaxLength(RefreshToken.MaxReasonLength).IsUnicode(false);
        b.Property(t => t.CreatedByIp).HasMaxLength(RefreshToken.MaxIpLength).IsUnicode(false);
        b.Property(t => t.RowVersion).IsRowVersion();

        b.HasOne<TenantUser>().WithMany()
            .HasForeignKey(t => new { t.TenantId, t.TenantUserId })
            .HasPrincipalKey(u => new { u.TenantId, u.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}
