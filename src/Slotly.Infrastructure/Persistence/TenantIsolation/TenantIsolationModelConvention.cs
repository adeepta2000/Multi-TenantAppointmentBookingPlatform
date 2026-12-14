using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Slotly.Domain.Common;
using Slotly.Domain.Tenancy;

namespace Slotly.Infrastructure.Persistence.TenantIsolation;

/// <summary>
/// LAYER 1 of tenant isolation (BR-01, spec §2.2): global query filters applied BY CONVENTION.
/// <para>
/// Every entity type implementing <see cref="ITenantEntity"/> gets, automatically and with no opt-out:
/// <list type="bullet">
/// <item>the named query filter <see cref="FilterKey"/>: <c>e.TenantId == currentTenant</c>;</item>
/// <item>an index led by TenantId (added unless the entity already declares one);</item>
/// <item>a required foreign key to Tenants (no cascade: tenants are deactivated, never deleted);</item>
/// <item>TenantId as a concurrency token, so every UPDATE and DELETE EF issues carries
/// <c>WHERE ... AND TenantId = @original</c>. Together with the SaveChanges interceptor (layer 2), which
/// pins the original value to the current tenant, a write can never land on another tenant's row,
/// even for a detached entity whose TenantId was forged before it was attached.</item>
/// </list>
/// </para>
/// <para>
/// No developer decides per entity whether to add a filter: that decision is where leaks come from.
/// To make an entity tenant-scoped, implement <see cref="ITenantEntity"/>. That is all.
/// </para>
/// <para>
/// The filter is NAMED (EF Core 10 named filters) so it can coexist with other named filters such as a
/// future soft-delete filter. EF refuses to mix anonymous and named filters on one entity, so an
/// anonymous <c>HasQueryFilter(e =&gt; ...)</c> added to a tenant entity later fails model building
/// instead of silently replacing the tenant filter.
/// </para>
/// </summary>
public static class TenantIsolationModelConvention
{
    /// <summary>The key of the tenant query filter on every tenant-scoped entity.</summary>
    public const string FilterKey = "TenantIsolation";

    /// <summary>Must be called at the END of <c>OnModelCreating</c>, after all entity configurations.</summary>
    public static void Apply(ModelBuilder modelBuilder, SlotlyDbContext context)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        ArgumentNullException.ThrowIfNull(context);

        // EF recognises the DbContext constant and re-binds it to the executing context instance on
        // every query, so the filter always compares against THAT context's tenant.
        var currentTenantId = Expression.Property(Expression.Constant(context), nameof(SlotlyDbContext.CurrentTenantId));

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().ToList())
        {
            var clrType = entityType.ClrType;

            if (clrType == typeof(Tenant))
            {
                // The tenant root has no TenantId: its own Id is the tenant id. Filtering it keeps one
                // tenant from reading another's row (owner email and phone included).
                modelBuilder.Entity(clrType).HasQueryFilter(
                    FilterKey,
                    BuildFilter(clrType, nameof(Tenant.Id), currentTenantId));
                continue;
            }

            if (!typeof(ITenantEntity).IsAssignableFrom(clrType))
            {
                continue;
            }

            if (entityType.IsOwned())
            {
                throw new InvalidOperationException(
                    $"{clrType.Name} implements {nameof(ITenantEntity)} but is an owned type. Owned types cannot carry query filters; " +
                    "they are isolated through their owner, so do not implement ITenantEntity on them.");
            }

            if (entityType.BaseType is not null)
            {
                // Query filters live on the root of an inheritance hierarchy and apply to every derived type.
                var root = entityType.GetRootType();
                if (!typeof(ITenantEntity).IsAssignableFrom(root.ClrType))
                {
                    throw new InvalidOperationException(
                        $"{clrType.Name} implements {nameof(ITenantEntity)} but its hierarchy root {root.ClrType.Name} does not. " +
                        "The root must be tenant-scoped so the filter covers the whole hierarchy.");
                }

                continue;
            }

            var builder = modelBuilder.Entity(clrType);

            builder.HasQueryFilter(FilterKey, BuildFilter(clrType, nameof(ITenantEntity.TenantId), currentTenantId));

            builder.Property(nameof(ITenantEntity.TenantId))
                .IsRequired()
                .IsConcurrencyToken();

            // Every tenant entity gets an index LED by TenantId. If a configuration already declared a
            // composite index starting with TenantId (e.g. unique (TenantId, Key)), that one serves every
            // TenantId-only seek, so a second single-column index would only cost writes.
            var hasTenantLedIndex = entityType.GetIndexes()
                .Any(i => i.Properties[0].Name == nameof(ITenantEntity.TenantId));
            if (!hasTenantLedIndex)
            {
                builder.HasIndex(nameof(ITenantEntity.TenantId));
            }

            builder.HasOne(typeof(Tenant))
                .WithMany()
                .HasForeignKey(nameof(ITenantEntity.TenantId))
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);
        }
    }

    private static LambdaExpression BuildFilter(Type clrType, string keyProperty, Expression currentTenantId)
    {
        // e => (long?)e.<keyProperty> == context.CurrentTenantId
        // When no tenant is resolved CurrentTenantId is null, the comparison is never true and the
        // query returns nothing: isolation fails closed.
        var entity = Expression.Parameter(clrType, "e");
        var key = Expression.Convert(Expression.Property(entity, keyProperty), typeof(long?));
        return Expression.Lambda(Expression.Equal(key, currentTenantId), entity);
    }
}
