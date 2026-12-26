using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Domain.Bookings;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Bookings;

/// <param name="TimeoutMilliseconds">How long an attempt waits for its turn before it gives up with a 409.</param>
public sealed record BookingLockOptions(int TimeoutMilliseconds = 5000);

/// <summary>
/// The lock that serialises booking attempts for one staff member or resource on one local date (spec §2.5).
/// <para>
/// WHY A LOCK. "No two bookings of one person overlap" is a rule between ROWS, about INTERVALS. PostgreSQL can state it
/// in the schema: an exclusion constraint on a <c>tstzrange</c>, with the <c>btree_gist</c> extension for the plain
/// equality columns:
/// <code>
/// EXCLUDE USING gist (tenant_id WITH =, staff_member_id WITH =, tstzrange(occupied_start, occupied_end) WITH &amp;&amp;)
///     WHERE (status IN (1, 2, 3, 4))
/// </code>
/// and the database would then refuse the second booking by itself. SQL Server has no exclusion constraint: a unique
/// index compares for equality only, so it stops two bookings at 10:00 but not one at 10:00 and one at 10:15. And under
/// READ COMMITTED two transactions can each look, each see a free slot, and each insert. So attempts are made to take
/// turns with an application lock, and each one looks again when its turn comes.
/// </para>
/// <para>
/// The owner is the TRANSACTION: SQL Server releases the lock at commit or rollback, so an exception, a timeout or a
/// lost connection can never leave one behind, and there is no release call to forget.
/// </para>
/// <para>
/// SECURITY. This file is on the raw-SQL allow-list. It reads and writes no table; the only SQL is the call below, with
/// parameters. The tenant is in every key, taken from the tenant context here and not from the caller.
/// </para>
/// </summary>
public sealed class BookingSlotLock(SlotlyDbContext db, ITenantContext tenant, BookingLockOptions options)
{
    /// <summary>
    /// Takes every lock, one after the other in <see cref="BookingLockKeys.InOrder"/>, whatever order the ids come in.
    /// False when one could not be had in time: the caller must roll back, which releases those it did get.
    /// </summary>
    public async Task<bool> AcquireAsync(
        IEnumerable<long> staffIds, IEnumerable<long> resourceIds, IReadOnlyCollection<DateOnly> dates, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The booking lock belongs to a transaction. Begin one first.");
        }

        foreach (var key in BookingLockKeys.InOrder(tenant.RequiredTenantId, staffIds, resourceIds, dates))
        {
            if (!await AcquireAsync(key, ct))
            {
                return false;
            }
        }

        return true;
    }

    private async Task<bool> AcquireAsync(string key, CancellationToken ct)
    {
        // The answer is the procedure's RETURN CODE. ExecuteSql itself returns rows affected, which for this is -1
        // whether the lock was granted or not.
        var code = new SqlParameter("@code", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await db.Database.ExecuteSqlRawAsync(
            """
            EXEC @code = sp_getapplock
                @Resource = @key, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = @timeout
            """,
            [code, new SqlParameter("@key", SqlDbType.NVarChar, 255) { Value = key }, new SqlParameter("@timeout", options.TimeoutMilliseconds)],
            ct);

        return (int)code.Value switch
        {
            0 or 1 => true,         // granted at once, or after waiting
            -1 or -2 or -3 => false, // timed out, cancelled, chosen as deadlock victim
            var error => throw new InvalidOperationException($"sp_getapplock failed with {error} for '{key}'."),
        };
    }
}
