using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Slotly.ArchitectureTests.Support;
using Slotly.Domain.Common;
using Slotly.Domain.Tenancy;
using Slotly.Domain.Throwaway;
using Slotly.Infrastructure.Persistence;
using Slotly.Infrastructure.Persistence.TenantIsolation;

namespace Slotly.ArchitectureTests.TenantIsolation;

/// <summary>
/// LAYER 3 of tenant isolation (BR-01, spec §2.2). The single highest-value test in the project:
/// an entity added later without a tenant filter fails CI instead of leaking another business's data.
/// NEVER delete, skip or loosen these tests.
/// </summary>
public sealed class TenantQueryFilterArchitectureTests
{
    private static readonly IModel Model = ModelFactory.SlotlyDesignTimeModel();

    [Fact]
    public void Every_tenant_entity_has_the_tenant_query_filter_and_its_supporting_schema()
    {
        var violations = TenantFilterInspector.FindViolations(Model);

        Assert.True(
            violations.Count == 0,
            "Tenant isolation violations in the EF model (each is a potential cross-tenant data leak):" +
            Environment.NewLine + string.Join(Environment.NewLine, violations.Select(v => " - " + v)));
    }

    [Fact]
    public void Every_tenant_entity_has_a_non_null_query_filter()
    {
        // The literal form of the rule, kept alongside the stricter inspector above.
        var offenders = Model.GetEntityTypes()
            .Where(t => typeof(ITenantEntity).IsAssignableFrom(t.ClrType))
            .Where(t => t.GetRootType().FindDeclaredQueryFilter(TenantIsolationModelConvention.FilterKey)?.Expression is null)
            .Select(t => t.ClrType.Name)
            .ToList();

        Assert.True(offenders.Count == 0, "Tenant entities without a query filter: " + string.Join(", ", offenders));
    }

    [Fact]
    public void The_check_is_not_vacuous_every_known_tenant_entity_is_in_the_model()
    {
        // If model discovery broke, the tests above would pass over an empty set. Guard against that.
        var tenantEntities = Model.GetEntityTypes()
            .Where(t => typeof(ITenantEntity).IsAssignableFrom(t.ClrType))
            .Select(t => t.ClrType)
            .ToHashSet();

        Assert.Superset(
            new HashSet<Type>
            {
                typeof(TenantDomain), typeof(TenantSetting), typeof(ApiKey), typeof(ProbeCustomer), typeof(ProbeNote),
                typeof(Slotly.Domain.Identity.TenantUser), typeof(Slotly.Domain.Identity.Role), typeof(Slotly.Domain.Identity.RolePermission),
                typeof(Slotly.Domain.Identity.TenantUserRole), typeof(Slotly.Domain.Identity.TenantInvitation), typeof(Slotly.Domain.Identity.RefreshToken),
            },
            tenantEntities);
    }

    [Fact]
    public void Every_ITenantEntity_in_the_codebase_is_mapped_so_none_is_persisted_by_a_side_door()
    {
        var mapped = Model.GetEntityTypes().Select(t => t.ClrType).ToHashSet();

        var unmapped = typeof(ITenantEntity).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(ITenantEntity).IsAssignableFrom(t))
            .Where(t => !mapped.Contains(t))
            .Select(t => t.FullName)
            .ToList();

        Assert.True(unmapped.Count == 0, "ITenantEntity types not mapped in SlotlyDbContext: " + string.Join(", ", unmapped));
    }

    [Fact]
    public void The_tenant_root_is_filtered_to_the_current_tenant()
    {
        var tenant = Model.FindEntityType(typeof(Tenant))!;
        Assert.NotNull(tenant.FindDeclaredQueryFilter(TenantIsolationModelConvention.FilterKey)?.Expression);
    }

    // ------------------------------------------------------------------------------------------
    // Tests of the test: prove the inspector actually catches the mistakes it exists to catch.
    // ------------------------------------------------------------------------------------------

    [Fact]
    public void Inspector_reports_a_tenant_entity_without_a_filter()
    {
        var violations = TenantFilterInspector.FindViolations(BrokenModel());

        Assert.Contains(violations, v => v.StartsWith($"{nameof(UnfilteredEntity)}: no '{TenantIsolationModelConvention.FilterKey}' query filter", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.StartsWith($"{nameof(UnfilteredEntity)}: TenantId must be a concurrency token", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.StartsWith($"{nameof(UnfilteredEntity)}: no index is led by TenantId", StringComparison.Ordinal));
    }

    [Fact]
    public void Inspector_reports_a_filter_that_does_not_compare_tenant_ids()
    {
        var violations = TenantFilterInspector.FindViolations(BrokenModel());

        Assert.Contains(violations, v => v.StartsWith($"{nameof(AlwaysTrueFilterEntity)}: the '{TenantIsolationModelConvention.FilterKey}' filter is not exactly", StringComparison.Ordinal));
    }

    [Fact]
    public void Inspector_reports_an_entity_with_a_TenantId_column_that_forgot_the_interface()
    {
        var violations = TenantFilterInspector.FindViolations(BrokenModel());

        Assert.Contains(violations, v => v.StartsWith($"{nameof(ForgotTheInterfaceEntity)} has a TenantId column but does not implement", StringComparison.Ordinal));
    }

    private static IModel BrokenModel()
    {
        var options = new DbContextOptionsBuilder<BrokenContext>()
            .UseSqlServer("Server=model-only;Database=model-only;Trusted_Connection=True")
            .Options;
        using var context = new BrokenContext(options);
        return context.GetService<IDesignTimeModel>().Model;
    }

    private sealed class BrokenContext(DbContextOptions<BrokenContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            // Deliberately NOT using TenantIsolationModelConvention: this is what a hand-rolled,
            // per-entity approach looks like when someone forgets.
            modelBuilder.Entity<UnfilteredEntity>();
            modelBuilder.Entity<AlwaysTrueFilterEntity>().HasQueryFilter(TenantIsolationModelConvention.FilterKey, e => true);
            modelBuilder.Entity<ForgotTheInterfaceEntity>();
        }
    }

    private sealed class UnfilteredEntity : ITenantEntity
    {
        public long Id { get; set; }
        public long TenantId { get; set; }
    }

    private sealed class AlwaysTrueFilterEntity : ITenantEntity
    {
        public long Id { get; set; }
        public long TenantId { get; set; }
    }

    private sealed class ForgotTheInterfaceEntity
    {
        public long Id { get; set; }
        public long TenantId { get; set; }
    }
}
