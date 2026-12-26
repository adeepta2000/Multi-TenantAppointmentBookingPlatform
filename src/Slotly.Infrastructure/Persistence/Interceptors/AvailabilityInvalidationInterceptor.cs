using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Domain.Scheduling.Availability;
using Slotly.Infrastructure.Scheduling.Availability;

namespace Slotly.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Invalidates the tenant's cached slots whenever something the availability engine reads was saved (spec §2.3):
/// any <see cref="IAffectsAvailability"/> row inserted, updated or deleted, in whichever service it happened.
/// <para>
/// Always AFTER the change is visible to others. Inside an explicit transaction that is its commit, not
/// SaveChanges: a request in between would read the old rows and cache them under the new version.
/// </para>
/// </summary>
public sealed class AvailabilityInvalidationInterceptor(ITenantContext tenantContext, SlotCacheVersion versions) : ISaveChangesInterceptor, IDbTransactionInterceptor
{
    private bool _saving;
    private bool _awaitingCommit;

    public ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Note(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Note(eventData.Context);
        return result;
    }

    public async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        await SavedAsync(eventData.Context);
        return result;
    }

    public int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        SavedAsync(eventData.Context).GetAwaiter().GetResult();
        return result;
    }

    public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) => CommittedAsync();

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => CommittedAsync().GetAwaiter().GetResult();

    public Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        _awaitingCommit = false;
        return Task.CompletedTask;
    }

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => _awaitingCommit = false;

    private void Note(DbContext? context) =>
        _saving = context is not null
                  && context.ChangeTracker.Entries<IAffectsAvailability>().Any(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);

    private async Task SavedAsync(DbContext? context)
    {
        if (!_saving)
        {
            return;
        }

        _saving = false;
        if (context?.Database.CurrentTransaction is not null)
        {
            _awaitingCommit = true;
            return;
        }

        await RenewAsync();
    }

    private async Task CommittedAsync()
    {
        if (_awaitingCommit)
        {
            _awaitingCommit = false;
            await RenewAsync();
        }
    }

    // The isolation interceptor has already refused any write without a tenant.
    private Task RenewAsync() => tenantContext.TenantId is { } tenantId ? versions.RenewAsync(tenantId) : Task.CompletedTask;
}
