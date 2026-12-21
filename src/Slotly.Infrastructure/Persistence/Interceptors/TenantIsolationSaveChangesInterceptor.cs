using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Domain.Common;
using Slotly.Domain.Tenancy;

namespace Slotly.Infrastructure.Persistence.Interceptors;

/// <summary>
/// LAYER 2 of tenant isolation (BR-01, spec §2.2): stamps and validates TenantId on every write.
/// <list type="bullet">
/// <item><b>Insert</b>: requires a resolved tenant. An unset TenantId is stamped from the context; a
/// TenantId already set to a different tenant is rejected.</item>
/// <item><b>Update</b>: both the original and the current TenantId must equal the current tenant.
/// This closes the write-side hole query filters do not cover: an entity loaded in one context and
/// saved in another, and an attempt to move a row to another tenant.</item>
/// <item><b>Delete</b>: the original TenantId must equal the current tenant.</item>
/// </list>
/// A violation throws <see cref="TenantIsolationViolationException"/> before anything reaches the
/// database, and is logged as a security event.
/// </summary>
public sealed partial class TenantIsolationSaveChangesInterceptor(
    ITenantContext tenantContext,
    ILogger<TenantIsolationSaveChangesInterceptor> logger) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Enforce(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Enforce(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Enforce(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        // The interceptor runs before SaveChanges' own DetectChanges; detect now so states are accurate.
        context.ChangeTracker.DetectChanges();

        var current = tenantContext.TenantId;

        foreach (var entry in context.ChangeTracker.Entries())
        {
            switch (entry.Entity)
            {
                case ITenantEntity tenantEntity:
                    EnforceTenantEntity(entry, tenantEntity, current);
                    break;

                case Tenant tenant when current is not null
                                        && entry.State is EntityState.Modified or EntityState.Deleted
                                        && tenant.Id != current:
                    throw Violation(entry, current, tenant.Id, "modify another tenant's Tenant row");
            }
        }
    }

    private void EnforceTenantEntity(EntityEntry entry, ITenantEntity entity, long? current)
    {
        if (entry.State is EntityState.Unchanged or EntityState.Detached)
        {
            return;
        }

        if (current is not { } tenantId)
        {
            throw Violation(entry, current, entity.TenantId, $"{entry.State.ToString().ToLowerInvariant()} without a resolved tenant");
        }

        var tenantIdProperty = entry.Property(nameof(ITenantEntity.TenantId));

        switch (entry.State)
        {
            case EntityState.Added:
                // A temporary value is EF's placeholder, propagated through a composite (TenantId, Id)
                // foreign key from a principal that is itself not yet stamped. It names no tenant, so it
                // is treated exactly like an unset TenantId and stamped from the context.
                if (entity.TenantId == 0 || tenantIdProperty.IsTemporary)
                {
                    tenantIdProperty.CurrentValue = tenantId;
                    tenantIdProperty.IsTemporary = false;
                }
                else if (entity.TenantId != tenantId)
                {
                    throw Violation(entry, current, entity.TenantId, "insert a row for another tenant");
                }

                break;

            case EntityState.Modified:
                var original = (long)tenantIdProperty.OriginalValue!;
                if (original != tenantId)
                {
                    throw Violation(entry, current, original, "update another tenant's row");
                }

                if (entity.TenantId != tenantId)
                {
                    throw Violation(entry, current, entity.TenantId, "move a row to another tenant");
                }

                break;

            case EntityState.Deleted:
                var originalForDelete = (long)tenantIdProperty.OriginalValue!;
                if (originalForDelete != tenantId)
                {
                    throw Violation(entry, current, originalForDelete, "delete another tenant's row");
                }

                break;
        }
    }

    private TenantIsolationViolationException Violation(EntityEntry entry, long? currentTenant, long entityTenant, string attempted)
    {
        var entityName = entry.Metadata.ClrType.Name;
        LogViolation(logger, entityName, attempted, currentTenant, entityTenant);
        return new TenantIsolationViolationException(
            $"Tenant isolation violation: attempted to {attempted} ({entityName}, current tenant {currentTenant?.ToString() ?? "none"}, row tenant {entityTenant}).");
    }

    [LoggerMessage(
        EventId = 9001,
        EventName = "TenantIsolationViolation",
        Level = LogLevel.Critical,
        Message = "SECURITY: tenant isolation violation on {Entity}: attempted to {Attempted}. Current tenant {CurrentTenant}, row tenant {RowTenant}.")]
    private static partial void LogViolation(ILogger logger, string entity, string attempted, long? currentTenant, long rowTenant);
}
