using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Slotly.Domain.Billing;
using Slotly.Domain.Tenancy;
using Slotly.Shared.Ids;

namespace Slotly.Infrastructure.Persistence.Configurations;

// Tenant-scoped configurations below never mention a query filter, the TenantId index or the
// Tenants foreign key: TenantIsolationModelConvention adds those to every ITenantEntity.

internal sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> b)
    {
        b.ToTable("Tenants");
        b.HasKey(t => t.Id);

        b.Property(t => t.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(t => t.PublicId).IsUnique();

        b.Property(t => t.Slug).HasMaxLength(TenantSlug.MaxLength).IsRequired();
        b.HasIndex(t => t.Slug).IsUnique();

        b.Property(t => t.BusinessName).HasMaxLength(200).IsRequired();
        b.Property(t => t.BusinessType).HasColumnType("tinyint");
        b.Property(t => t.OwnerEmail).HasMaxLength(256).IsRequired();
        b.Property(t => t.OwnerPhone).HasMaxLength(32);
        b.Property(t => t.TimeZoneId).HasMaxLength(60).IsRequired();
        b.Property(t => t.CurrencyCode).HasMaxLength(3).IsFixedLength().IsUnicode(false).IsRequired();
        b.Property(t => t.Locale).HasMaxLength(10).IsRequired();
        b.Property(t => t.WeekStartsOn).HasConversion<byte>().HasColumnType("tinyint");
        b.Property(t => t.Status).HasColumnType("tinyint");
        b.Property(t => t.AccentColorHex).HasMaxLength(7).IsFixedLength().IsUnicode(false).IsRequired()
            .HasDefaultValue(Tenant.DefaultAccentColorHex);
        b.Property(t => t.LogoPath).HasMaxLength(500);
        b.Property(t => t.FaviconPath).HasMaxLength(500);
        b.Property(t => t.BookingPageStyle).HasColumnType("tinyint");
        b.Property(t => t.TimeFormat).HasColumnType("tinyint").HasDefaultValue(TimeFormat.TwelveHour).HasSentinel((TimeFormat)0);
        b.Property(t => t.DateFormat).HasColumnType("tinyint").HasDefaultValue(DateFormat.DayMonthYear).HasSentinel((DateFormat)0);
        b.Property(t => t.RowVersion).IsRowVersion();

        b.HasOne<Plan>().WithMany().HasForeignKey(t => t.PlanId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(t => t.Status);
    }
}

internal sealed class TenantDomainConfiguration : IEntityTypeConfiguration<TenantDomain>
{
    public void Configure(EntityTypeBuilder<TenantDomain> b)
    {
        b.ToTable("TenantDomains");
        b.HasKey(d => d.Id);

        // Unique across the platform: one host resolves to exactly one tenant.
        b.Property(d => d.Domain).HasMaxLength(TenantDomain.MaxDomainLength).IsUnicode(false).IsRequired();
        b.HasIndex(d => d.Domain).IsUnique();

        b.Property(d => d.VerificationToken).HasMaxLength(100).IsUnicode(false).IsRequired();
        b.Property(d => d.SslStatus).HasColumnType("tinyint");
    }
}

internal sealed class TenantSettingConfiguration : IEntityTypeConfiguration<TenantSetting>
{
    public void Configure(EntityTypeBuilder<TenantSetting> b)
    {
        b.ToTable("TenantSettings");
        b.HasKey(s => s.Id);

        b.Property(s => s.Key).HasMaxLength(TenantSetting.MaxKeyLength).IsRequired();
        b.Property(s => s.Value).HasMaxLength(TenantSetting.MaxValueLength);
        b.Property(s => s.DataType).HasColumnType("tinyint");
        b.Property(s => s.RowVersion).IsRowVersion();

        b.HasIndex(s => new { s.TenantId, s.Key }).IsUnique();
    }
}

internal sealed class ApiKeyConfiguration : IEntityTypeConfiguration<ApiKey>
{
    public void Configure(EntityTypeBuilder<ApiKey> b)
    {
        b.ToTable("ApiKeys");
        b.HasKey(k => k.Id);

        b.Property(k => k.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(k => k.PublicId).IsUnique();
        b.Property(k => k.Name).HasMaxLength(ApiKey.MaxNameLength).IsRequired();

        // Unique across the platform: the prefix is how a presented key finds its row (and so its
        // tenant) before any tenant is known. It is a random lookup handle, not tenant data.
        b.Property(k => k.KeyPrefix).HasMaxLength(ApiKey.KeyPrefixLength).IsUnicode(false).IsRequired();
        b.HasIndex(k => k.KeyPrefix).IsUnique();

        b.Property(k => k.KeyHash).HasMaxLength(ApiKey.HashLength).IsFixedLength().IsRequired();

        // Covering index for the tenant's own key list (settings screen), TenantId first.
        b.HasIndex(k => new { k.TenantId, k.RevokedAtUtc });
    }
}

internal sealed class PlanConfiguration : IEntityTypeConfiguration<Plan>
{
    public void Configure(EntityTypeBuilder<Plan> b)
    {
        b.ToTable("Plans");
        b.HasKey(p => p.Id);

        b.Property(p => p.Code).HasMaxLength(40).IsUnicode(false).IsRequired();
        b.HasIndex(p => p.Code).IsUnique();
        b.Property(p => p.Name).HasMaxLength(100).IsRequired();
        b.Property(p => p.CurrencyCode).HasMaxLength(3).IsFixedLength().IsUnicode(false).IsRequired();

        // The plan every self-serve signup starts its trial on (FR-1.1, FR-2.6). Limits and features
        // arrive with billing in phase 9; until then the trial length is all a plan decides.
        b.HasData(new
        {
            Id = Plan.StarterId,
            Code = Plan.StarterCode,
            Name = "Starter",
            MonthlyPrice = 19m,
            AnnualPrice = 190m,
            CurrencyCode = "USD",
            IsPublic = true,
            DisplayOrder = 1,
            TrialDays = 14,
            CreatedAtUtc = new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc),
        });
    }
}
