using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Slotly.Infrastructure.Persistence;

/// <summary>Recognises SQL Server constraint violations, so a lost race surfaces as a named 409, not a 500.</summary>
public static class SqlErrors
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;
    private const int DeadlockVictim = 1205;

    /// <summary>True when SQL Server rolled the transaction back to break a deadlock. Nothing of it was saved.</summary>
    public static bool IsDeadlock(Exception exception) =>
        (exception as SqlException ?? exception.InnerException as SqlException) is { Number: DeadlockVictim };

    /// <summary>True when the save failed on any unique index or constraint.</summary>
    public static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation };

    /// <summary>True when the save failed on the unique index named <paramref name="indexName"/>.</summary>
    public static bool IsUniqueViolation(DbUpdateException exception, string indexName) =>
        exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation } sql
        && sql.Message.Contains(indexName, StringComparison.OrdinalIgnoreCase);
}
