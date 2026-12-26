using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Slotly.Domain.Common;
using Slotly.Domain.Identity;
using Slotly.Domain.Scheduling;
using Slotly.Shared.Ids;

namespace Slotly.Infrastructure.Persistence.Configurations;

// Scheduling configuration (spec §3.2). TenantIsolationModelConvention adds the query filter, the Tenants
// foreign key and the TenantId concurrency token to every entity here.
//
// As in identity, every reference between tenant rows is a COMPOSITE foreign key (TenantId, XId) onto an
// alternate key (TenantId, Id): the database itself refuses a row that links two tenants (Tenant A's service
// offered at Tenant B's location), even if every application-level check were bypassed. Every index that
// serves a query leads with TenantId.
//
// LOCAL WALL-CLOCK TIME (BR-05, spec §2.4). Recurring rules are TIME columns holding local time in the
// location's IANA zone: not DATETIME, not UTC, not an offset. A salon opens at 9am in summer and in winter;
// a stored UTC time would shift it twice a year in any DST zone. Each configuration that holds one says so,
// and LocalTimeSchemaTests fails the build if one changes type.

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
        b.Property(l => l.Latitude).HasPrecision(9, 6);
        b.Property(l => l.Longitude).HasPrecision(9, 6);
        b.Property(l => l.RowVersion).IsRowVersion();
        b.Ignore(l => l.Details);

        b.HasIndex(l => new { l.TenantId, l.IsActive, l.DisplayOrder });

        b.HasMany(l => l.Hours).WithOne()
            .HasForeignKey(h => new { h.TenantId, h.LocationId })
            .HasPrincipalKey(l => new { l.TenantId, l.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.Navigation(l => l.Hours).UsePropertyAccessMode(PropertyAccessMode.Field);

        b.HasMany(l => l.Holidays).WithOne()
            .HasForeignKey(h => new { h.TenantId, h.LocationId })
            .HasPrincipalKey(l => new { l.TenantId, l.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.Navigation(l => l.Holidays).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

/// <summary>
/// OpenTime and CloseTime are <c>TIME</c> columns holding LOCAL WALL-CLOCK TIME in the location's zone
/// (BR-05). Not DATETIME, not UTC, not an offset: "opens at 9am" means 9am in summer and in winter, and a
/// stored UTC time would move the opening by an hour at every DST change.
/// </summary>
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

/// <summary>
/// HolidayDate is a date on the location's own calendar. StartTime and EndTime (a partial closure) are
/// <c>TIME</c> columns holding LOCAL WALL-CLOCK TIME in the location's zone (BR-05): not DATETIME, not UTC,
/// not an offset. Holidays belong to ONE location; the others stay open.
/// </summary>
internal sealed class LocationHolidayConfiguration : IEntityTypeConfiguration<LocationHoliday>
{
    public void Configure(EntityTypeBuilder<LocationHoliday> b)
    {
        b.ToTable("LocationHolidays");
        b.HasKey(h => h.Id);

        b.Property(h => h.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(h => h.PublicId).IsUnique();
        b.Property(h => h.HolidayDate).HasColumnType("date");
        b.Property(h => h.Name).HasMaxLength(LocationHoliday.MaxNameLength).IsRequired();
        b.Property(h => h.StartTime).HasColumnType("time(0)");
        b.Property(h => h.EndTime).HasColumnType("time(0)");

        b.HasIndex(h => new { h.TenantId, h.LocationId, h.HolidayDate });
    }
}

internal sealed class ServiceCategoryConfiguration : IEntityTypeConfiguration<ServiceCategory>
{
    public void Configure(EntityTypeBuilder<ServiceCategory> b)
    {
        b.ToTable("ServiceCategories");
        b.HasKey(c => c.Id);
        b.HasAlternateKey(c => new { c.TenantId, c.Id });
        b.Property(c => c.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(c => c.PublicId).IsUnique();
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
        b.Ignore(s => s.Details);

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

        b.HasMany(s => s.Variants).WithOne()
            .HasForeignKey(v => new { v.TenantId, v.ServiceId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.Navigation(s => s.Variants).UsePropertyAccessMode(PropertyAccessMode.Field);

        b.HasMany(s => s.ResourceTypes).WithOne()
            .HasForeignKey(r => new { r.TenantId, r.ServiceId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.Navigation(s => s.ResourceTypes).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class ServiceVariantConfiguration : IEntityTypeConfiguration<ServiceVariant>
{
    public void Configure(EntityTypeBuilder<ServiceVariant> b)
    {
        b.ToTable("ServiceVariants");
        b.HasKey(v => v.Id);
        b.HasAlternateKey(v => new { v.TenantId, v.Id });

        b.Property(v => v.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(v => v.PublicId).IsUnique();
        b.Property(v => v.Name).HasMaxLength(ServiceVariant.MaxNameLength).IsRequired();

        b.HasIndex(v => new { v.TenantId, v.ServiceId, v.Name }).IsUnique();
    }
}

internal sealed class ServiceResourceTypeConfiguration : IEntityTypeConfiguration<ServiceResourceType>
{
    public void Configure(EntityTypeBuilder<ServiceResourceType> b)
    {
        b.ToTable("ServiceResourceTypes");
        b.HasKey(r => r.Id);
        b.HasIndex(r => new { r.TenantId, r.ServiceId, r.ResourceTypeId }).IsUnique();
        b.HasIndex(r => new { r.TenantId, r.ResourceTypeId });

        b.HasOne<ResourceType>().WithMany()
            .HasForeignKey(r => new { r.TenantId, r.ResourceTypeId })
            .HasPrincipalKey(t => new { t.TenantId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);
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
        b.Property(s => s.PhotoPath).HasMaxLength(StaffMember.MaxPhotoPathLength);
        b.Property(s => s.Bio).HasMaxLength(StaffMember.MaxBioLength);
        b.Property(s => s.RowVersion).IsRowVersion();
        b.Ignore(s => s.Details);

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
        b.HasAlternateKey(s => new { s.TenantId, s.Id });
        b.HasIndex(s => new { s.TenantId, s.StaffMemberId, s.ServiceId }).IsUnique();

        // "Who can perform this service?" — the availability engine's first question.
        b.HasIndex(s => new { s.TenantId, s.ServiceId });

        b.HasOne<Service>().WithMany()
            .HasForeignKey(s => new { s.TenantId, s.ServiceId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasMany(s => s.VariantOverrides).WithOne()
            .HasForeignKey(v => new { v.TenantId, v.StaffServiceId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.Navigation(s => s.VariantOverrides).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class StaffServiceVariantConfiguration : IEntityTypeConfiguration<StaffServiceVariant>
{
    public void Configure(EntityTypeBuilder<StaffServiceVariant> b)
    {
        b.ToTable("StaffServiceVariants");
        b.HasKey(v => v.Id);
        b.HasIndex(v => new { v.TenantId, v.StaffServiceId, v.ServiceVariantId }).IsUnique();
        b.HasIndex(v => new { v.TenantId, v.ServiceVariantId });

        b.HasOne<ServiceVariant>().WithMany()
            .HasForeignKey(v => new { v.TenantId, v.ServiceVariantId })
            .HasPrincipalKey(v => new { v.TenantId, v.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// StartTime and EndTime are <c>TIME</c> columns holding LOCAL WALL-CLOCK TIME in the location's zone
/// (BR-05). Not DATETIME, not UTC, not an offset: a 9-to-5 shift is 9 to 5 on both sides of a DST change.
/// EffectiveFrom and EffectiveTo are local calendar dates, both inclusive (FR-3.6): a schedule change ends
/// rows and adds new ones, so a past date always resolves to the hours that applied then.
/// </summary>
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

/// <summary>
/// StartTime and EndTime are <c>TIME</c> columns holding LOCAL WALL-CLOCK TIME (BR-05). Not DATETIME, not
/// UTC, not an offset: lunch at 1pm is 1pm in summer and in winter. DayOfWeek is set for a recurring break,
/// SpecificDate for a one-off; the check constraint holds a row to exactly one of them.
/// </summary>
internal sealed class StaffBreakConfiguration : IEntityTypeConfiguration<StaffBreak>
{
    public void Configure(EntityTypeBuilder<StaffBreak> b)
    {
        b.ToTable("StaffBreaks", t => t.HasCheckConstraint(
            "CK_StaffBreaks_RecurringOrOneOff",
            "([IsRecurring] = 1 AND [DayOfWeek] IS NOT NULL AND [SpecificDate] IS NULL) OR ([IsRecurring] = 0 AND [DayOfWeek] IS NULL AND [SpecificDate] IS NOT NULL)"));
        b.HasKey(x => x.Id);

        b.Property(x => x.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(x => x.PublicId).IsUnique();
        b.Property(x => x.DayOfWeek).HasConversion<byte?>().HasColumnType("tinyint");
        b.Property(x => x.SpecificDate).HasColumnType("date");
        b.Property(x => x.StartTime).HasColumnType("time(0)");
        b.Property(x => x.EndTime).HasColumnType("time(0)");
        b.Property(x => x.Name).HasMaxLength(StaffBreak.MaxNameLength).IsRequired();

        b.HasIndex(x => new { x.TenantId, x.StaffMemberId, x.DayOfWeek });
        b.HasIndex(x => new { x.TenantId, x.StaffMemberId, x.SpecificDate });

        b.HasOne<StaffMember>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.StaffMemberId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>
/// StartDateTimeLocal and EndDateTimeLocal hold LOCAL WALL-CLOCK date-times, not instants (BR-05): "off from
/// 1pm on Tuesday" is 1pm at the location. They are the only DATETIME2 columns in the schema that are not
/// UTC, which is why their names end in Local and why they opt out of the UTC converter every other DateTime
/// gets: read back as UTC they would be converted a second time.
/// </summary>
internal sealed class StaffTimeOffConfiguration : IEntityTypeConfiguration<StaffTimeOff>
{
    private static readonly ValueConverter<DateTime, DateTime> WallClock = new(
        v => DateTime.SpecifyKind(v, DateTimeKind.Unspecified),
        v => DateTime.SpecifyKind(v, DateTimeKind.Unspecified));

    public void Configure(EntityTypeBuilder<StaffTimeOff> b)
    {
        b.ToTable("StaffTimeOff");
        b.HasKey(t => t.Id);

        b.Property(t => t.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(t => t.PublicId).IsUnique();
        b.Property(t => t.StartDateTimeLocal).HasColumnType("datetime2(0)").HasConversion(WallClock);
        b.Property(t => t.EndDateTimeLocal).HasColumnType("datetime2(0)").HasConversion(WallClock);
        b.Property(t => t.Reason).HasMaxLength(StaffTimeOff.MaxReasonLength);
        b.Property(t => t.Status).HasColumnType("tinyint");
        b.Property(t => t.Notes).HasMaxLength(StaffTimeOff.MaxNotesLength);
        b.Property(t => t.RowVersion).IsRowVersion();
        b.Ignore(t => t.FirstDay);
        b.Ignore(t => t.LastDay);

        // "Who is off in this window?", and the manager's queue of open requests.
        b.HasIndex(t => new { t.TenantId, t.StaffMemberId, t.StartDateTimeLocal, t.EndDateTimeLocal });
        b.HasIndex(t => new { t.TenantId, t.Status, t.StartDateTimeLocal });

        b.HasOne<StaffMember>().WithMany()
            .HasForeignKey(t => new { t.TenantId, t.StaffMemberId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.HasOne<TenantUser>().WithMany()
            .HasForeignKey(t => new { t.TenantId, t.ApprovedById })
            .HasPrincipalKey(u => new { u.TenantId, u.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ResourceTypeConfiguration : IEntityTypeConfiguration<ResourceType>
{
    public void Configure(EntityTypeBuilder<ResourceType> b)
    {
        b.ToTable("ResourceTypes");
        b.HasKey(t => t.Id);
        b.HasAlternateKey(t => new { t.TenantId, t.Id });

        b.Property(t => t.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(t => t.PublicId).IsUnique();
        b.Property(t => t.Name).HasMaxLength(ResourceType.MaxNameLength).IsRequired();
        b.HasIndex(t => new { t.TenantId, t.Name }).IsUnique();
    }
}

internal sealed class ResourceConfiguration : IEntityTypeConfiguration<Resource>
{
    public void Configure(EntityTypeBuilder<Resource> b)
    {
        b.ToTable("Resources");
        b.HasKey(r => r.Id);
        b.HasAlternateKey(r => new { r.TenantId, r.Id });

        b.Property(r => r.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(r => r.PublicId).IsUnique();
        b.Property(r => r.Name).HasMaxLength(Resource.MaxNameLength).IsRequired();

        // Two locations may each have a "Room 1"; one location may not have two.
        b.HasIndex(r => new { r.TenantId, r.LocationId, r.Name }).IsUnique();

        // "Which instances of this type are here?" — the engine's resource question.
        b.HasIndex(r => new { r.TenantId, r.ResourceTypeId, r.LocationId });

        b.HasOne<ResourceType>().WithMany()
            .HasForeignKey(r => new { r.TenantId, r.ResourceTypeId })
            .HasPrincipalKey(t => new { t.TenantId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Location>().WithMany()
            .HasForeignKey(r => new { r.TenantId, r.LocationId })
            .HasPrincipalKey(l => new { l.TenantId, l.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CustomFieldConfiguration : IEntityTypeConfiguration<CustomField>
{
    public void Configure(EntityTypeBuilder<CustomField> b)
    {
        b.ToTable("CustomFields");
        b.HasKey(f => f.Id);

        b.Property(f => f.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(f => f.PublicId).IsUnique();
        b.Property(f => f.Label).HasMaxLength(CustomField.MaxLabelLength).IsRequired();
        b.Property(f => f.FieldType).HasColumnType("tinyint");
        b.Ignore(f => f.Options);

        b.HasIndex(f => new { f.TenantId, f.ServiceId, f.DisplayOrder });

        b.HasOne<Service>().WithMany()
            .HasForeignKey(f => new { f.TenantId, f.ServiceId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// SameDayCutoffTime is a <c>TIME</c> column holding LOCAL WALL-CLOCK TIME (BR-05): not DATETIME, not UTC,
/// not an offset. "No same-day bookings after 4pm" means 4pm at the location, all year.
/// </summary>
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
        b.Ignore(p => p.Rules);

        // One policy per location, and exactly ONE tenant default (LocationId NULL). No filter: SQL Server's
        // unique index then treats NULL as a value, which is what makes the default unique.
        b.HasIndex(p => new { p.TenantId, p.LocationId }).IsUnique().HasFilter(null);

        b.HasOne<Location>().WithMany()
            .HasForeignKey(p => new { p.TenantId, p.LocationId })
            .HasPrincipalKey(l => new { l.TenantId, l.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
