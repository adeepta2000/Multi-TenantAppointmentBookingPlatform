using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Domain.Common;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Tenancy;

/// <summary>
/// Hard-deletes every tenant-scoped row of the CURRENT tenant (FR-1.7). It works from the EF model, not a
/// hand-kept list: every <see cref="ITenantEntity"/> is purged, so a table added next phase is purged too
/// without anyone remembering to add it here. Tables are emptied children-first, in foreign-key order.
/// <para>
/// Each delete is a set-based <c>ExecuteDelete</c> composed from LINQ, so the tenant query filter applies,
/// and an explicit <c>TenantId == current</c> predicate is added as well. Nothing here can reach another
/// tenant's rows, and no raw SQL is involved.
/// </para>
/// </summary>
public sealed class TenantDataPurger(SlotlyDbContext db, ITenantContext tenantContext)
{
    private static readonly MethodInfo PurgeSetMethod =
        typeof(TenantDataPurger).GetMethod(nameof(PurgeSetAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>Purges every tenant table. Must run inside the caller's transaction.</summary>
    public async Task<IReadOnlyDictionary<string, int>> PurgeAsync(CancellationToken ct)
    {
        var tenantId = tenantContext.RequiredTenantId;
        var deleted = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var entityType in DeletionOrder(db.Model))
        {
            var task = (Task<int>)PurgeSetMethod.MakeGenericMethod(entityType.ClrType).Invoke(null, [db, tenantId, ct])!;
            deleted[entityType.GetTableName() ?? entityType.ClrType.Name] = await task;
        }

        return deleted;
    }

    /// <summary>
    /// Every tenant entity, ordered so that a dependent table comes before each tenant table it references.
    /// Public for the architecture test that proves the order is complete and valid.
    /// </summary>
    public static IReadOnlyList<IEntityType> DeletionOrder(IModel model)
    {
        var tenantTypes = model.GetEntityTypes()
            .Where(e => typeof(ITenantEntity).IsAssignableFrom(e.ClrType) && e.BaseType is null && !e.IsOwned())
            .OrderBy(e => e.ClrType.FullName, StringComparer.Ordinal)
            .ToList();

        var ordered = new List<IEntityType>();
        var state = new Dictionary<IEntityType, bool>(); // false = visiting, true = done

        void Visit(IEntityType type)
        {
            if (state.TryGetValue(type, out var done))
            {
                if (!done)
                {
                    throw new InvalidOperationException($"Foreign-key cycle through {type.ClrType.Name}: tenant purge order cannot be derived.");
                }

                return;
            }

            state[type] = false;

            // Dependents first: every tenant entity holding a foreign key TO this one.
            foreach (var dependent in tenantTypes.Where(t => t != type && t.GetForeignKeys().Any(fk => fk.PrincipalEntityType == type)))
            {
                Visit(dependent);
            }

            state[type] = true;
            ordered.Add(type);
        }

        foreach (var type in tenantTypes)
        {
            Visit(type);
        }

        return ordered;
    }

    private static Task<int> PurgeSetAsync<T>(SlotlyDbContext db, long tenantId, CancellationToken ct)
        where T : class, ITenantEntity =>
        db.Set<T>().Where(e => e.TenantId == tenantId).ExecuteDeleteAsync(ct);
}
