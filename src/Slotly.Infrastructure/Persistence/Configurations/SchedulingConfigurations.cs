using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Slotly.Domain.Common;
using Slotly.Domain.Scheduling;
using Slotly.Shared.Ids;

namespace Slotly.Infrastructure.Persistence.Configurations;

// Scheduling configuration (spec §3.2). TenantIsolationModelConvention adds the query filter, the Tenants
// foreign key and the TenantId concurrency token to every entity here.
//
// As in identity, every reference between tenant rows is a COMPOSITE foreign key (TenantId, XId) onto an
// alternate key (TenantId, Id): the database itself refuses a row that links two tenants (Tenant A's service
// offered at Tenant B's location), even if every application-level check were bypassed. Every index that
// serves a query leads with TenantId. Recurring rules are TIME columns holding local wall-clock time (BR-05).

internal sealed class LocationConfiguration : IEntityTypeConfiguration<Location>
{
    public void Configure(EntityTypeBuilder<Location> b)
    {
        b.ToTable("Locations");
        b.HasKey(l => l.Id);
        b.HasAlternateKey(l => new { l.TenantId, l.Id });

        b.Property(l => l.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(l => l.PublicId).IsUnique();
        b.Property(l => l.Name).HasMaxLength(Location.MaxNameLength).IsRequired();
        b.Property(l => l.AddressLine1).HasMaxLength(Location.MaxAddressLength);
        b.Property(l => l.AddressLine2).HasMaxLength(Location.MaxAddressLength);
        b.Property(l => l.City).HasMaxLength(Location.MaxCityLength);
        b.Property(l => l.Phone).HasMaxLength(Location.MaxPhoneLength);
        b.Property(l => l.TimeZoneId).HasMaxLength(IanaTimeZone.MaxLength).IsRequired();
        b.Property(l => l.RowVersion).IsRowVersion();

        b.HasIndex(l => new { l.TenantId, l.IsActive, l.DisplayOrder });

        b.HasMany(l => l.Hours).WithOne()
            .HasForeignKey(h => new { h.TenantId, h.LocationId })
            .HasPrincipalKey(l => new { l.TenantId, l.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.Navigation(l => l.Hours).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class BusinessHoursConfiguration : IEntityTypeConfiguration<BusinessHours>
{
    public void Configure(EntityTypeBuilder<BusinessHours> b)
    {
        b.ToTable("BusinessHours");
        b.HasKey(h => h.Id);
        b.Property(h => h.DayOfWeek).HasConversion<byte>().HasColumnType("tinyint");
        b.Property(h => h.OpenTime).HasColumnType("time(0)");
        b.Property(h => h.CloseTime).HasColumnType("time(0)");

        b.HasIndex(h => new { h.TenantId, h.LocationId, h.DayOfWeek }).IsUnique();
    }
}

internal sealed class ServiceCategoryConfiguration : IEntityTypeConfiguration<ServiceCategory>
{
    public void Configure(EntityTypeBuilder<ServiceCategory> b)
    {
        b.ToTable("ServiceCategories");
        b.HasKey(c => c.Id);
        b.HasAlternateKey(c => new { c.TenantId, c.Id });
        b.Property(c => c.Name).HasMaxLength(ServiceCategory.MaxNameLength).IsRequired();
        b.HasIndex(c => new { c.TenantId, c.Name }).IsUnique();
    }
}

internal sealed class ServiceConfiguration : IEntityTypeConfiguration<Service>
{
    public void Configure(EntityTypeBuilder<Service> b)
    {
        b.ToTable("Services");
        b.HasKey(s => s.Id);
        b.HasAlternateKey(s => new { s.TenantId, s.Id });

        b.Property(s => s.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(s => s.PublicId).IsUnique();
        b.Property(s => s.Name).HasMaxLength(Service.MaxNameLength).IsRequired();
        b.Property(s => s.Description).HasMaxLength(Service.MaxDescriptionLength);
        b.Property(s => s.DepositType).HasColumnType("tinyint");
        b.Property(s => s.DeliveryMode).HasColumnType("tinyint");
        b.Property(s => s.ColorHex).HasMaxLength(7).IsFixedLength().IsUnicode(false).IsRequired();
        b.Property(s => s.RowVersion).IsRowVersion();

        // The booking page's service list.
        b.HasIndex(s => new { s.TenantId, s.IsActive, s.DisplayOrder });

        b.HasOne<ServiceCategory>().WithMany()
            .HasForeignKey(s => new { s.TenantId, s.CategoryId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasMany(s => s.Locations).WithOne()
            .HasForeignKey(l => new { l.TenantId, l.ServiceId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.Navigation(s => s.Locations).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class ServiceLocationConfiguration : IEntityTypeConfiguration<ServiceLocation>
{
    public void Configure(EntityTypeBuilder<ServiceLocation> b)
    {
        b.ToTable("ServiceLocations");
        b.HasKey(l => l.Id);
        b.HasIndex(l => new { l.TenantId, l.ServiceId, l.LocationId }).IsUnique();
        b.HasIndex(l => new { l.TenantId, l.LocationId });

        b.HasOne<Location>().WithMany()
            .HasForeignKey(l => new { l.TenantId, l.LocationId })
            .HasPrincipalKey(l => new { l.TenantId, l.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StaffMemberConfiguration : IEntityTypeConfiguration<StaffMember>
{
    public void Configure(EntityTypeBuilder<StaffMember> b)
    {
        b.ToTable("StaffMembers");
        b.HasKey(s => s.Id);
        b.HasAlternateKey(s => new { s.TenantId, s.Id });

        b.Property(s => s.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(s => s.PublicId).IsUnique();
        b.Property(s => s.FirstName).HasMaxLength(StaffMember.MaxNameLength).IsRequired();
        b.Property(s => s.LastName).HasMaxLength(StaffMember.MaxNameLength).IsRequired();
        b.Property(s => s.DisplayName).HasMaxLength(StaffMember.MaxDisplayNameLength).IsRequired();
        b.Property(s => s.Email).HasMaxLength(EmailAddress.MaxLength);
        b.Property(s => s.Phone).HasMaxLength(StaffMember.MaxPhoneLength);
        b.Property(s => s.RowVersion).IsRowVersion();

        b.HasIndex(s => new { s.TenantId, s.IsActive, s.DisplayOrder });

        b.HasOne<Location>().WithMany()
            .HasForeignKey(s => new { s.TenantId, s.PrimaryLocationId })
            .HasPrincipalKey(l => new { l.TenantId, l.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasMany(s => s.Services).WithOne()
            .HasForeignKey(x => new { x.TenantId, x.StaffMemberId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.Navigation(s => s.Services).UsePropertyAccessMode(PropertyAccessMode.Field);

        b.HasMany(s => s.Schedules).WithOne()
            .HasForeignKey(x => new { x.TenantId, x.StaffMemberId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.Navigation(s => s.Schedules).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class StaffServiceConfiguration : IEntityTypeConfiguration<StaffService>
{
    public void Configure(EntityTypeBuilder<StaffService> b)
    {
        b.ToTable("StaffServices");
        b.HasKey(s => s.Id);
        b.HasIndex(s => new { s.TenantId, s.StaffMemberId, s.ServiceId }).IsUnique();

        // "Who can perform this service?" — the availability engine's first question.
        b.HasIndex(s => new { s.TenantId, s.ServiceId });

        b.HasOne<Service>().WithMany()
            .HasForeignKey(s => new { s.TenantId, s.ServiceId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StaffScheduleConfiguration : IEntityTypeConfiguration<StaffSchedule>
{
    public void Configure(EntityTypeBuilder<StaffSchedule> b)
    {
        b.ToTable("StaffSchedules");
        b.HasKey(s => s.Id);
        b.Property(s => s.DayOfWeek).HasConversion<byte>().HasColumnType("tinyint");
        b.Property(s => s.StartTime).HasColumnType("time(0)");
        b.Property(s => s.EndTime).HasColumnType("time(0)");
        b.Property(s => s.RowVersion).IsRowVersion();

        b.HasIndex(s => new { s.TenantId, s.StaffMemberId, s.DayOfWeek, s.EffectiveFrom });
        b.HasIndex(s => new { s.TenantId, s.LocationId });

        b.HasOne<Location>().WithMany()
            .HasForeignKey(s => new { s.TenantId, s.LocationId })
            .HasPrincipalKey(l => new { l.TenantId, l.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class BookingPolicyConfiguration : IEntityTypeConfiguration<BookingPolicy>
{
    public void Configure(EntityTypeBuilder<BookingPolicy> b)
    {
        b.ToTable("BookingPolicies");
        b.HasKey(p => p.Id);
        b.Property(p => p.SameDayCutoffTime).HasColumnType("time(0)");
        b.Property(p => p.SlotMode).HasColumnType("tinyint");
        b.Property(p => p.LateCancellationFeeType).HasColumnType("tinyint");
        b.Property(p => p.AnyStaffStrategy).HasColumnType("tinyint");
        b.Property(p => p.RowVersion).IsRowVersion();

        // One policy per location, and exactly ONE tenant default (LocationId NULL). No filter: SQL Server's
        // unique index then treats NULL as a value, which is what makes the default unique.
        b.HasIndex(p => new { p.TenantId, p.LocationId }).IsUnique().HasFilter(null);

        b.HasOne<Location>().WithMany()
            .HasForeignKey(p => new { p.TenantId, p.LocationId })
            .HasPrincipalKey(l => new { l.TenantId, l.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
