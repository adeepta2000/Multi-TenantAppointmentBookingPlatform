using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Slotly.Domain.Throwaway;
using Slotly.Shared.Ids;

namespace Slotly.Infrastructure.Persistence.Configurations;

// THROWAWAY — phase-1 probe entities. Delete with the types in Slotly.Domain.Throwaway.

internal sealed class ProbeCustomerConfiguration : IEntityTypeConfiguration<ProbeCustomer>
{
    public void Configure(EntityTypeBuilder<ProbeCustomer> b)
    {
        b.ToTable("ProbeCustomers");
        b.HasKey(c => c.Id);

        b.Property(c => c.PublicId).HasMaxLength(PublicIds.Length).IsFixedLength().IsUnicode(false).IsRequired();
        b.HasIndex(c => c.PublicId).IsUnique();
        b.Property(c => c.Name).HasMaxLength(200).IsRequired();
        b.Property(c => c.Phone).HasMaxLength(32).IsRequired();

        // Unique per tenant, never globally (BR-16): the same phone may exist at two tenants.
        b.HasIndex(c => new { c.TenantId, c.Phone }).IsUnique();

        b.HasMany(c => c.Notes).WithOne().HasForeignKey(n => n.ProbeCustomerId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(c => c.Notes).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class ProbeNoteConfiguration : IEntityTypeConfiguration<ProbeNote>
{
    public void Configure(EntityTypeBuilder<ProbeNote> b)
    {
        b.ToTable("ProbeNotes");
        b.HasKey(n => n.Id);
        b.Property(n => n.Text).HasMaxLength(1000).IsRequired();
        b.HasIndex(n => new { n.TenantId, n.ProbeCustomerId });
    }
}
