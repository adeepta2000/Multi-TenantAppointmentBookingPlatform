namespace Slotly.Domain.Common;

/// <summary>
/// Marks an entity as tenant-scoped data (BR-01, CLAUDE.md Rule 1).
/// <para>
/// Implementing this interface is the ONLY thing a developer does to make an entity tenant-isolated.
/// Persistence then applies, by convention and without exception:
/// a global query filter (layer 1), TenantId stamping and cross-tenant write validation in a
/// SaveChanges interceptor (layer 2), a TenantId index, a foreign key to Tenants and a concurrency
/// token on TenantId. An architecture test (layer 3) fails the build if any of these is missing.
/// </para>
/// <para>
/// Domain code never assigns <see cref="TenantId"/>. The interceptor stamps it on insert from the
/// resolved tenant context and rejects any write whose TenantId differs from that context.
/// </para>
/// </summary>
public interface ITenantEntity
{
    long TenantId { get; set; }
}
