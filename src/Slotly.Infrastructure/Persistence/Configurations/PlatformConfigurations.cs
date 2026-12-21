using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Slotly.Domain.Common;
using Slotly.Domain.Identity;
using Slotly.Domain.Platform;
using Slotly.Domain.Tenancy;
using Slotly.Shared.Ids;

namespace Slotly.Infrastructure.Persistence.Configurations;

// Platform tables. None is an ITenantEntity: they belong to Slotly's own staff, not to a tenant.
// ImpersonationSessions and PlatformAuditLogs carry a TenantId as a REFERENCE to the affected tenant;
// they are exempted from the tenant-filter architecture check by name (a reviewed security decision,
// see TenantFilterInspector.PlatformEntitiesReferencingTenantId).

internal sealed class PlatformUserConfiguration : IEntityTypeConfiguration<PlatformUser>
{
    public void Configure(EntityTypeBuilder<PlatformUser> b)
    {
        b.ToTable("PlatformUsers");
        b.HasKey(u => u.Id);

        b.Property(u => u.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(u => u.PublicId).IsUnique();

        // Global: platform staff are one organisation. Entirely separate from TenantUsers.Email.
        b.Property(u => u.Email).HasMaxLength(EmailAddress.MaxLength).IsRequired();
        b.HasIndex(u => u.Email).IsUnique();

        b.Property(u => u.PasswordHash).HasMaxLength(TenantUser.MaxPasswordHashLength).IsUnicode(false).IsRequired();
        b.Property(u => u.DisplayName).HasMaxLength(PlatformUser.MaxDisplayNameLength).IsRequired();
        b.Property(u => u.Role).HasColumnType("tinyint");
        b.Property(u => u.RowVersion).IsRowVersion();
    }
}

internal sealed class ImpersonationSessionConfiguration : IEntityTypeConfiguration<ImpersonationSession>
{
    public void Configure(EntityTypeBuilder<ImpersonationSession> b)
    {
        b.ToTable("ImpersonationSessions");
        b.HasKey(s => s.Id);

        b.Property(s => s.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(s => s.PublicId).IsUnique();
        b.Property(s => s.Reason).HasMaxLength(ImpersonationSession.MaxReasonLength).IsRequired();
        b.Property(s => s.EndReason).HasMaxLength(ImpersonationSession.MaxEndReasonLength).IsUnicode(false);
        b.Property(s => s.IpAddress).HasMaxLength(ImpersonationSession.MaxIpLength).IsUnicode(false);

        b.HasOne<PlatformUser>().WithMany().HasForeignKey(s => s.PlatformUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(s => new { s.TenantId, s.StartedAtUtc });
        b.HasIndex(s => new { s.PlatformUserId, s.StartedAtUtc });
    }
}

internal sealed class PlatformAuditLogConfiguration : IEntityTypeConfiguration<PlatformAuditLog>
{
    public void Configure(EntityTypeBuilder<PlatformAuditLog> b)
    {
        b.ToTable("PlatformAuditLogs");
        b.HasKey(l => l.Id);

        b.Property(l => l.Action).HasMaxLength(PlatformAuditLog.MaxActionLength).IsUnicode(false).IsRequired();
        b.Property(l => l.HttpMethod).HasMaxLength(10).IsUnicode(false);
        b.Property(l => l.Path).HasMaxLength(PlatformAuditLog.MaxPathLength);
        b.Property(l => l.Details).HasMaxLength(PlatformAuditLog.MaxDetailsLength);
        b.Property(l => l.IpAddress).HasMaxLength(ImpersonationSession.MaxIpLength).IsUnicode(false);
        b.Property(l => l.CorrelationId).HasMaxLength(PlatformAuditLog.MaxCorrelationIdLength).IsUnicode(false);

        b.HasOne<PlatformUser>().WithMany().HasForeignKey(l => l.PlatformUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Tenant>().WithMany().HasForeignKey(l => l.TenantId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ImpersonationSession>().WithMany().HasForeignKey(l => l.ImpersonationSessionId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(l => new { l.TenantId, l.CreatedAtUtc });
        b.HasIndex(l => new { l.ImpersonationSessionId, l.CreatedAtUtc });
    }
}
