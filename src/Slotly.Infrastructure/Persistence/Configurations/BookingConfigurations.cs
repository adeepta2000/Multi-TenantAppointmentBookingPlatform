using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Slotly.Domain.Bookings;
using Slotly.Domain.Common;
using Slotly.Domain.Identity;
using Slotly.Domain.Scheduling;
using Slotly.Shared.Ids;

namespace Slotly.Infrastructure.Persistence.Configurations;

// Bookings and customers (spec §3.2). As in the scheduling configuration, every reference between tenant rows is a
// COMPOSITE foreign key (TenantId, XId): the database refuses a booking of Tenant A with Tenant B's customer.

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> b)
    {
        b.ToTable("Customers");
        b.HasKey(c => c.Id);
        b.HasAlternateKey(c => new { c.TenantId, c.Id });

        b.Property(c => c.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(c => c.PublicId).IsUnique();
        b.Property(c => c.FirstName).HasMaxLength(Customer.MaxNameLength).IsRequired();
        b.Property(c => c.LastName).HasMaxLength(Customer.MaxNameLength).IsRequired();
        b.Property(c => c.Phone).HasMaxLength(MobileNumber.MaxLength).IsUnicode(false).IsRequired();
        b.Property(c => c.Email).HasMaxLength(EmailAddress.MaxLength);
        b.Property(c => c.DateOfBirth).HasColumnType("date");
        b.Property(c => c.Gender).HasColumnType("tinyint");
        b.Property(c => c.BlockReason).HasMaxLength(Customer.MaxBlockReasonLength);

        // BR-16: unique per TENANT. The same number at another business is another customer, and that is not a duplicate.
        b.HasIndex(c => new { c.TenantId, c.Phone }).IsUnique().HasDatabaseName(PhoneIndex);
        b.HasIndex(c => new { c.TenantId, c.Email });
        b.HasIndex(c => new { c.TenantId, c.FirstName, c.LastName });

        b.HasOne<StaffMember>().WithMany()
            .HasForeignKey(c => new { c.TenantId, c.PreferredStaffId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }

    public const string PhoneIndex = "UX_Customers_Tenant_Phone";
}

internal sealed class BookingConfiguration : IEntityTypeConfiguration<Booking>
{
    public const string StaffOccupiedIndex = "IX_Bookings_Staff_Occupied";

    public void Configure(EntityTypeBuilder<Booking> b)
    {
        b.ToTable("Bookings", t => t.HasCheckConstraint(
            "CK_Bookings_Times",
            "[DurationMinutes] > 0 AND [BufferBeforeMinutes] >= 0 AND [BufferAfterMinutes] >= 0 AND [EndUtc] = DATEADD(MINUTE, [DurationMinutes], [StartUtc])"));
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });

        b.Property(x => x.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(x => x.PublicId).IsUnique();
        b.Property(x => x.BookingReference).HasMaxLength(BookingReference.MaxLength).IsRequired();
        b.HasIndex(x => new { x.TenantId, x.BookingReference }).IsUnique();

        // BR-02 in the schema: PERSISTED, so the overlap predicate compares two stored columns and an index serves it,
        // and computed, so no writer can store a booking whose occupied interval disagrees with its buffers.
        b.Property(x => x.OccupiedStartUtc).HasComputedColumnSql("DATEADD(MINUTE, -[BufferBeforeMinutes], [StartUtc])", stored: true);
        b.Property(x => x.OccupiedEndUtc).HasComputedColumnSql("DATEADD(MINUTE, [BufferAfterMinutes], [EndUtc])", stored: true);

        b.Property(x => x.StartLocal).HasColumnType("datetime2(0)").HasConversion(WallClock.Converter);
        b.Property(x => x.EndLocal).HasColumnType("datetime2(0)").HasConversion(WallClock.Converter);
        b.Property(x => x.ServiceNameSnapshot).HasMaxLength(Booking.MaxServiceNameLength).IsRequired();
        b.Property(x => x.StaffNameSnapshot).HasMaxLength(StaffMember.MaxDisplayNameLength).IsRequired();
        b.Property(x => x.LateCancellationFeeTypeSnapshot).HasColumnType("tinyint");
        b.Property(x => x.Status).HasColumnType("tinyint");
        b.Property(x => x.Source).HasColumnType("tinyint");
        b.Property(x => x.CustomerNote).HasMaxLength(Booking.MaxNoteLength);
        b.Property(x => x.StaffNote).HasMaxLength(Booking.MaxNoteLength);
        b.Property(x => x.CancellationReason).HasMaxLength(Booking.MaxReasonLength);
        b.Property(x => x.ManageTokenHash).HasMaxLength(128);
        b.Property(x => x.RowVersion).IsRowVersion();

        // The hot one: every overlap check, inside the booking lock and in the availability search (spec §2.5).
        b.HasIndex(x => new { x.TenantId, x.StaffMemberId, x.OccupiedStartUtc, x.OccupiedEndUtc })
            .IncludeProperties(x => x.Status)
            .HasDatabaseName(StaffOccupiedIndex);

        b.HasIndex(x => new { x.TenantId, x.StartUtc, x.Status }); // calendar loads
        b.HasIndex(x => new { x.TenantId, x.CustomerId });         // a customer's history
        b.HasIndex(x => new { x.TenantId, x.ManageTokenHash });    // the customer's own link

        Reference<Location>(b, nameof(Booking.LocationId));
        Reference<Service>(b, nameof(Booking.ServiceId));
        Reference<ServiceVariant>(b, nameof(Booking.ServiceVariantId));
        Reference<StaffMember>(b, nameof(Booking.StaffMemberId));
        Reference<Customer>(b, nameof(Booking.CustomerId));
        Reference<TenantUser>(b, nameof(Booking.CancelledById));
        Reference<Booking>(b, nameof(Booking.RescheduledFromBookingId));

        b.HasMany(x => x.Resources).WithOne()
            .HasForeignKey(r => new { r.TenantId, r.BookingId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Resources).UsePropertyAccessMode(PropertyAccessMode.Field);

        b.HasMany(x => x.History).WithOne()
            .HasForeignKey(h => new { h.TenantId, h.BookingId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.History).UsePropertyAccessMode(PropertyAccessMode.Field);
    }

    private static void Reference<TPrincipal>(EntityTypeBuilder<Booking> b, string key)
        where TPrincipal : class =>
        b.HasOne<TPrincipal>().WithMany()
            .HasForeignKey(nameof(Booking.TenantId), key)
            .HasPrincipalKey(nameof(Booking.TenantId), nameof(Booking.Id))
            .OnDelete(DeleteBehavior.Restrict);
}

internal sealed class BookingResourceConfiguration : IEntityTypeConfiguration<BookingResource>
{
    public void Configure(EntityTypeBuilder<BookingResource> b)
    {
        b.ToTable("BookingResources");
        b.HasKey(r => r.Id);
        b.HasIndex(r => new { r.TenantId, r.ResourceId, r.BookingId }); // the resource-conflict query
        b.HasIndex(r => new { r.TenantId, r.BookingId, r.ResourceId }).IsUnique();

        b.HasOne<Resource>().WithMany()
            .HasForeignKey(r => new { r.TenantId, r.ResourceId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class BookingStatusHistoryConfiguration : IEntityTypeConfiguration<BookingStatusHistory>
{
    public void Configure(EntityTypeBuilder<BookingStatusHistory> b)
    {
        b.ToTable("BookingStatusHistory");
        b.HasKey(h => h.Id);
        b.Property(h => h.FromStatus).HasColumnType("tinyint");
        b.Property(h => h.ToStatus).HasColumnType("tinyint");
        b.Property(h => h.Reason).HasMaxLength(Booking.MaxReasonLength);
        b.HasIndex(h => new { h.TenantId, h.BookingId });

        b.HasOne<TenantUser>().WithMany()
            .HasForeignKey(h => new { h.TenantId, h.ChangedById })
            .HasPrincipalKey(u => new { u.TenantId, u.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
