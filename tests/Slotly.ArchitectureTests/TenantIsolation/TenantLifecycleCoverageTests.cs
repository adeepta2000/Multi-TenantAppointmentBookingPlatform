using Microsoft.EntityFrameworkCore.Metadata;
using Slotly.ArchitectureTests.Support;
using Slotly.Domain.Common;
using Slotly.Infrastructure.Tenancy;

namespace Slotly.ArchitectureTests.TenantIsolation;

/// <summary>
/// FR-1.7 stays true as the model grows: every tenant table is covered by the data export (or excluded with
/// a stated reason) and by hard deletion. A new ITenantEntity that nobody thought about fails here.
/// </summary>
public sealed class TenantLifecycleCoverageTests
{
    private static readonly IModel Model = ModelFactory.SlotlyDesignTimeModel();

    private static IReadOnlyList<Type> TenantEntityTypes() =>
        Model.GetEntityTypes().Select(e => e.ClrType).Where(typeof(ITenantEntity).IsAssignableFrom).OrderBy(t => t.Name).ToList();

    [Fact]
    public void Every_tenant_entity_is_exported_or_explicitly_excluded()
    {
        var missing = TenantEntityTypes().Where(t => !TenantDataExporter.Coverage.ContainsKey(t)).Select(t => t.Name).ToList();
        var stale = TenantDataExporter.Coverage.Keys.Where(t => !TenantEntityTypes().Contains(t)).Select(t => t.Name).ToList();

        Assert.True(missing.Count == 0, "Tenant entities with no export decision (add them to TenantDataExporter.Coverage): " + string.Join(", ", missing));
        Assert.True(stale.Count == 0, "TenantDataExporter.Coverage lists types that are not tenant entities: " + string.Join(", ", stale));
    }

    [Fact]
    public void Hard_deletion_purges_every_tenant_entity_dependents_first()
    {
        var order = TenantDataPurger.DeletionOrder(Model);

        Assert.Equal(TenantEntityTypes().Count, order.Count);
        Assert.Equal(TenantEntityTypes().ToHashSet(), order.Select(e => e.ClrType).ToHashSet());

        // Every foreign key between tenant tables points to a table purged LATER than its dependent.
        var position = order.Select((e, i) => (e, i)).ToDictionary(x => x.e, x => x.i);
        foreach (var dependent in order)
        {
            foreach (var fk in dependent.GetForeignKeys().Where(fk => position.ContainsKey(fk.PrincipalEntityType) && fk.PrincipalEntityType != dependent))
            {
                Assert.True(
                    position[dependent] < position[fk.PrincipalEntityType],
                    $"{dependent.ClrType.Name} must be purged before {fk.PrincipalEntityType.ClrType.Name}.");
            }
        }
    }
}
