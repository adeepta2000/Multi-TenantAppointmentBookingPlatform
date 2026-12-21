using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Slotly.Domain.Common;
using Slotly.Domain.Tenancy;
using Slotly.Infrastructure.Persistence;
using Slotly.Infrastructure.Persistence.TenantIsolation;

namespace Slotly.ArchitectureTests.TenantIsolation;

/// <summary>
/// Inspects an EF model and reports every way a tenant-scoped entity could escape isolation.
/// Kept separate from the tests so it can itself be tested against a deliberately broken model.
/// </summary>
internal static class TenantFilterInspector
{
    private const string TenantIdName = nameof(ITenantEntity.TenantId);

    /// <summary>
    /// Platform-level tables that carry a TenantId column as a plain reference rather than as their
    /// isolation key (for example ImpersonationSessions, read by platform admins across tenants).
    /// Adding a type here exempts it from the tenant filter: that is a SECURITY DECISION. Call it out
    /// explicitly in review; never add one as part of an unrelated change.
    /// </summary>
    /// <remarks>
    /// SECURITY DECISION (phase 2, BR-18): ImpersonationSession and PlatformAuditLog are platform records
    /// ABOUT a tenant, written by platform staff and read by platform admins. They never hold tenant data
    /// themselves, no tenant user can reach them (they are only read through platform-audience endpoints,
    /// or through the active-session lookup keyed by the session's public id), and a tenant filter on them
    /// would hide the audit trail from the platform admins who must see it.
    /// </remarks>
    public static readonly IReadOnlySet<Type> PlatformEntitiesReferencingTenantId = new HashSet<Type>
    {
        typeof(Slotly.Domain.Platform.ImpersonationSession),
        typeof(Slotly.Domain.Platform.PlatformAuditLog),
    };

    public static IReadOnlyList<string> FindViolations(IModel model)
    {
        var violations = new List<string>();

        foreach (var entityType in model.GetEntityTypes())
        {
            var clr = entityType.ClrType;
            var isTenantEntity = typeof(ITenantEntity).IsAssignableFrom(clr);

            if (!isTenantEntity)
            {
                if (clr == typeof(Tenant))
                {
                    CheckFilter(entityType, nameof(Tenant.Id), violations);
                }
                else if (entityType.FindProperty(TenantIdName) is not null && !PlatformEntitiesReferencingTenantId.Contains(clr))
                {
                    violations.Add($"{clr.Name} has a {TenantIdName} column but does not implement {nameof(ITenantEntity)}, so it has no tenant filter.");
                }

                continue;
            }

            // Filters are declared on the hierarchy root and inherited by derived types.
            CheckFilter(entityType.GetRootType(), TenantIdName, violations, reportAs: clr);

            var tenantId = entityType.FindProperty(TenantIdName);
            if (tenantId is null)
            {
                violations.Add($"{clr.Name}: no {TenantIdName} property is mapped.");
                continue;
            }

            if (tenantId.IsNullable)
            {
                violations.Add($"{clr.Name}: {TenantIdName} must be NOT NULL.");
            }

            if (!tenantId.IsConcurrencyToken)
            {
                violations.Add($"{clr.Name}: {TenantIdName} must be a concurrency token so UPDATE/DELETE statements carry it in their WHERE clause.");
            }

            if (!entityType.GetIndexes().Any(i => i.Properties[0] == tenantId))
            {
                violations.Add($"{clr.Name}: no index is led by {TenantIdName}.");
            }

            if (!entityType.GetForeignKeys().Any(fk => fk.Properties.Count == 1 && fk.Properties[0] == tenantId && fk.PrincipalEntityType.ClrType == typeof(Tenant)))
            {
                violations.Add($"{clr.Name}: {TenantIdName} has no foreign key to Tenants.");
            }
        }

        return violations;
    }

    private static void CheckFilter(IReadOnlyEntityType entityType, string keyProperty, List<string> violations, Type? reportAs = null)
    {
        var name = (reportAs ?? entityType.ClrType).Name;
        var filter = entityType.FindDeclaredQueryFilter(TenantIsolationModelConvention.FilterKey);

        if (filter?.Expression is not { } lambda)
        {
            violations.Add($"{name}: no '{TenantIsolationModelConvention.FilterKey}' query filter.");
            return;
        }

        if (!IsTenantComparison(lambda, keyProperty))
        {
            violations.Add($"{name}: the '{TenantIsolationModelConvention.FilterKey}' filter is not exactly 'e.{keyProperty} == context.{nameof(SlotlyDbContext.CurrentTenantId)}' (found: {lambda}).");
        }
    }

    /// <summary>
    /// Strict structural match: the WHOLE body must be one equality between the entity's key and the
    /// context's current tenant. "e => true", "e.TenantId == x || ..." and the like are rejected.
    /// </summary>
    private static bool IsTenantComparison(LambdaExpression lambda, string keyProperty)
    {
        if (lambda.Parameters.Count != 1 || lambda.Body is not BinaryExpression { NodeType: ExpressionType.Equal } equal)
        {
            return false;
        }

        var parameter = lambda.Parameters[0];

        bool IsEntityKey(Expression e) =>
            StripConvert(e) is MemberExpression m && m.Member.Name == keyProperty && m.Expression == parameter;

        bool IsCurrentTenant(Expression e) =>
            StripConvert(e) is MemberExpression m
            && m.Member.Name == nameof(SlotlyDbContext.CurrentTenantId)
            && typeof(DbContext).IsAssignableFrom(m.Member.DeclaringType);

        return (IsEntityKey(equal.Left) && IsCurrentTenant(equal.Right))
               || (IsEntityKey(equal.Right) && IsCurrentTenant(equal.Left));
    }

    private static Expression StripConvert(Expression e) =>
        e is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } u ? StripConvert(u.Operand) : e;
}
