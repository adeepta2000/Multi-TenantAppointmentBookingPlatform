using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Slotly.Domain.Notifications;

namespace Slotly.Infrastructure.Persistence.Configurations;

// Notification templates and channel settings (spec §3.2). Tenant-scoped like everything else: the spec's
// "TenantId NULL = platform default" row is replaced by per-tenant copies made at signup, because a nullable
// TenantId cannot carry the tenant query filter (BR-01, spec §2.2). Platform defaults live in code
// (DefaultNotificationTemplates).

internal sealed class NotificationTemplateConfiguration : IEntityTypeConfiguration<NotificationTemplate>
{
    public void Configure(EntityTypeBuilder<NotificationTemplate> b)
    {
        b.ToTable("NotificationTemplates");
        b.HasKey(t => t.Id);
        b.Property(t => t.EventKey).HasMaxLength(NotificationEvents.MaxKeyLength).IsUnicode(false).IsRequired();
        b.Property(t => t.Channel).HasColumnType("tinyint");
        b.Property(t => t.Subject).HasMaxLength(NotificationTemplate.MaxSubjectLength);
        b.Property(t => t.Body).HasMaxLength(NotificationTemplate.MaxBodyLength).IsRequired();
        b.Property(t => t.WhatsAppTemplateName).HasMaxLength(NotificationTemplate.MaxWhatsAppNameLength);
        b.Property(t => t.WhatsAppTemplateStatus).HasColumnType("tinyint");
        b.Property(t => t.RowVersion).IsRowVersion();

        b.HasIndex(t => new { t.TenantId, t.EventKey, t.Channel }).IsUnique();
    }
}

internal sealed class NotificationSettingConfiguration : IEntityTypeConfiguration<NotificationSetting>
{
    public void Configure(EntityTypeBuilder<NotificationSetting> b)
    {
        b.ToTable("NotificationSettings");
        b.HasKey(s => s.Id);
        b.Property(s => s.EventKey).HasMaxLength(NotificationEvents.MaxKeyLength).IsUnicode(false).IsRequired();
        b.Property(s => s.Channel).HasColumnType("tinyint");

        b.HasIndex(s => new { s.TenantId, s.EventKey, s.Channel }).IsUnique();
    }
}
