using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Slotly.Application.Abstractions.Identity;
using Slotly.Domain.Common;

namespace Slotly.Infrastructure.Persistence.Interceptors;

/// <summary>Stamps CreatedAtUtc/CreatedById and UpdatedAtUtc/UpdatedById from the injected clock and actor.</summary>
public sealed class AuditSaveChangesInterceptor(TimeProvider clock, ICurrentActor actor) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Stamp(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Stamp(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Stamp(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        context.ChangeTracker.DetectChanges();
        var now = clock.GetUtcNow().UtcDateTime;

        foreach (var entry in context.ChangeTracker.Entries<IAuditable>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.StampCreated(now, actor.ActorId);
                    break;

                case EntityState.Modified:
                    entry.Entity.StampUpdated(now, actor.ActorId);
                    // Creation stamps are immutable.
                    entry.Property(nameof(IAuditable.CreatedAtUtc)).IsModified = false;
                    entry.Property(nameof(IAuditable.CreatedById)).IsModified = false;
                    break;
            }
        }
    }
}
