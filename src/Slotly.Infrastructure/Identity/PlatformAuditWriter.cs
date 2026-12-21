using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Slotly.Domain.Platform;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Identity;

/// <summary>
/// Writes platform audit entries in their own scope (no tenant, its own DbContext), so an entry never
/// rides along with, or is rolled back by, the request's own unit of work.
/// </summary>
public sealed class PlatformAuditWriter(IServiceScopeFactory scopes)
{
    /// <summary>Inserts an entry and returns its id.</summary>
    public async Task<long> WriteAsync(PlatformAuditLog entry, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlotlyDbContext>();
        db.PlatformAuditLogs.Add(entry);
        await db.SaveChangesAsync(ct);
        return entry.Id;
    }

    /// <summary>
    /// Records the outcome of an entry written ahead of the action (the request's status code). The only
    /// update the audit log ever receives: who did what, and when, is fixed at insert.
    /// </summary>
    public async Task CompleteAsync(long entryId, int statusCode, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlotlyDbContext>();
        var entry = await db.PlatformAuditLogs.SingleAsync(l => l.Id == entryId, ct);
        entry.Complete(statusCode);
        await db.SaveChangesAsync(ct);
    }
}
