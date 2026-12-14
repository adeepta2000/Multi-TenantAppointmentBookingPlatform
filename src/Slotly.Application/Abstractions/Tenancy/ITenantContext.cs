namespace Slotly.Application.Abstractions.Tenancy;

/// <summary>
/// The tenant the current unit of work acts for. Resolved once per request (or per background job,
/// from the job's arguments) and read-only to everything downstream.
/// <para>
/// When no tenant is resolved, <see cref="TenantId"/> is null and isolation fails CLOSED: query filters
/// match no rows and the SaveChanges interceptor refuses every tenant-scoped write.
/// </para>
/// </summary>
public interface ITenantContext
{
    long? TenantId { get; }

    bool IsResolved { get; }

    /// <summary>The resolved tenant id, or throws <see cref="TenantNotResolvedException"/>.</summary>
    long RequiredTenantId { get; }
}

/// <summary>
/// Write side of the tenant context, for the code that resolves the tenant: the tenant resolution
/// middleware and background-job runners. Nothing else should take a dependency on this.
/// </summary>
public interface ITenantContextSetter
{
    /// <summary>
    /// Sets the tenant for this scope. Setting the same tenant again is a no-op; setting a DIFFERENT
    /// tenant throws: a scope never switches tenant part-way through.
    /// </summary>
    void SetTenant(long tenantId);
}
