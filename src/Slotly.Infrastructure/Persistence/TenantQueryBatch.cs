using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Slotly.Infrastructure.Persistence;

/// <summary>
/// Sends several EF queries to SQL Server in ONE round trip. EF itself runs one query per round trip.
/// <para>
/// SECURITY. This file talks to ADO.NET, underneath the layer that applies the tenant query filter, so it is on the
/// raw-SQL allow-list. It keeps the filter by never accepting SQL: it takes only <see cref="IQueryable"/>s, and EF
/// writes their commands, filter included. Each command is then checked to carry the filter's own parameter with
/// the current tenant's id; one that does not is refused before anything is sent.
/// </para>
/// </summary>
public sealed class TenantQueryBatch(SlotlyDbContext db)
{
    /// <summary>The parameter EF generates for <see cref="SlotlyDbContext.CurrentTenantId"/> in the tenant query filter.</summary>
    public const string TenantParameter = "ef_filter__" + nameof(SlotlyDbContext.CurrentTenantId);

    private readonly List<(string Sql, DbParameter[] Parameters, Action<DbDataReader> ReadRow)> _queries = [];

    /// <summary>Adds a query. The list returned is filled by <see cref="ExecuteAsync"/>.</summary>
    /// <param name="query">Projected to named members, so that each column has its member's name.</param>
    /// <param name="read">Makes one result out of the current row.</param>
    public List<T> Add<TRow, T>(IQueryable<TRow> query, Func<DbDataReader, T> read)
    {
        using var command = query.CreateDbCommand();
        var parameters = command.Parameters.Cast<DbParameter>().ToArray();
        if (db.CurrentTenantId is not { } tenantId
            || !parameters.Any(p => p.ParameterName.TrimStart('@') == TenantParameter && p.Value is long value && value == tenantId))
        {
            throw new InvalidOperationException($"A query for {typeof(T).Name} is not filtered by the current tenant. It was not sent.");
        }

        command.Parameters.Clear(); // a parameter belongs to one command at a time
        var rows = new List<T>();
        _queries.Add((command.CommandText, parameters, reader => rows.Add(read(reader))));
        return rows;
    }

    public async Task ExecuteAsync(CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;
        if (opened)
        {
            await db.Database.OpenConnectionAsync(ct);
        }

        try
        {
            await using var batch = connection.CreateBatch();
            batch.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            foreach (var (sql, parameters, _) in _queries)
            {
                var command = batch.CreateBatchCommand();
                command.CommandText = sql;
                command.Parameters.AddRange(parameters);
                batch.BatchCommands.Add(command);
            }

            await using var reader = await batch.ExecuteReaderAsync(ct);
            foreach (var (_, _, readRow) in _queries)
            {
                while (await reader.ReadAsync(ct))
                {
                    readRow(reader);
                }

                await reader.NextResultAsync(ct);
            }
        }
        finally
        {
            if (opened)
            {
                await db.Database.CloseConnectionAsync();
            }
        }
    }
}

internal static class DbDataReaderExtensions
{
    /// <summary>The value of a column that is never NULL.</summary>
    public static T Get<T>(this DbDataReader reader, string column) => reader.GetFieldValue<T>(reader.GetOrdinal(column));

    /// <summary>
    /// The value of a nullable column. Asks SqlClient for <typeparamref name="T"/> itself: it converts DATE and TIME
    /// to DateOnly and TimeOnly, but not to their nullable forms.
    /// </summary>
    public static T? GetOrNull<T>(this DbDataReader reader, string column)
        where T : struct
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<T>(ordinal);
    }
}
