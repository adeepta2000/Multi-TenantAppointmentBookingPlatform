namespace Slotly.Infrastructure.Persistence.Connections;

/// <summary>
/// THE ESCAPE HATCH (spec §2.2). Chooses the database connection for a tenant.
/// <para>
/// Today every tenant shares ONE database (shared schema, TenantId discriminator), and the only
/// implementation, <see cref="SharedDatabaseConnectionResolver"/>, returns the same connection string
/// for every tenant. Database-per-tenant is deliberately NOT built.
/// </para>
/// <para>
/// The seam exists so that when an enterprise customer demands physical isolation, that one tenant can
/// be moved to its own database by adding a resolver that maps its id to a dedicated connection
/// string, with no change to domain or application code: <see cref="SlotlyDbContext"/> is already
/// configured per scope from this resolver, after the tenant is resolved. Moving a tenant would also
/// need per-database migrations and a data-copy runbook; none of that exists yet, on purpose.
/// </para>
/// <para>
/// A dedicated database does NOT replace the four isolation layers. Query filters, the SaveChanges
/// interceptor and the architecture tests stay on for every tenant, wherever its data lives.
/// </para>
/// </summary>
public interface ITenantConnectionResolver
{
    /// <param name="tenantId">The resolved tenant, or null for platform-level work (signup, platform admin).</param>
    string ResolveConnectionString(long? tenantId);
}

/// <summary>Every tenant, and platform-level work, uses the one shared database.</summary>
public sealed class SharedDatabaseConnectionResolver : ITenantConnectionResolver
{
    private readonly string _connectionString;

    public SharedDatabaseConnectionResolver(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
    }

    public string ResolveConnectionString(long? tenantId) => _connectionString;
}
