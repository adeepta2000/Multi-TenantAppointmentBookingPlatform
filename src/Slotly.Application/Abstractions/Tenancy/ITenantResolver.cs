using Slotly.Domain.Tenancy;

namespace Slotly.Application.Abstractions.Tenancy;

/// <summary>
/// What tenant resolution knows about a tenant: enough to set the tenant context, compare it with a
/// JWT claim (by public id) and pick a rate limit (by plan). Deliberately nothing more: this record is
/// cached in Redis, so it carries no tenant data.
/// </summary>
public sealed record ResolvedTenant(long TenantId, string PublicId, long PlanId, TenantStatus Status);

/// <summary>
/// Maps request credentials to a tenant (spec §2.2, "Tenant resolution"). Runs on every request, so
/// every lookup is cached: a warm request costs no database round trip.
/// <para>
/// These are the ONLY lookups that legitimately span tenants: no tenant is known yet, which is the
/// whole point. Implementations return a <see cref="ResolvedTenant"/> or null, never tenant data.
/// Deleted tenants do not resolve.
/// </para>
/// </summary>
public interface ITenantResolver
{
    /// <summary>Step 1: a verified custom domain (<c>booking.nadiasalon.com</c>).</summary>
    ValueTask<ResolvedTenant?> ResolveByCustomDomainAsync(string host, CancellationToken cancellationToken);

    /// <summary>Step 2: a subdomain slug (<c>nadia</c> from <c>nadia.slotly.app</c>).</summary>
    ValueTask<ResolvedTenant?> ResolveBySlugAsync(string slug, CancellationToken cancellationToken);

    /// <summary>Step 3: an <c>X-Api-Key</c> value. Null for malformed, unknown, revoked or expired keys.</summary>
    ValueTask<ResolvedTenant?> ResolveByApiKeyAsync(string presentedKey, CancellationToken cancellationToken);

    /// <summary>Step 4: the tenant public id carried in a VALIDATED JWT's tenant claim.</summary>
    ValueTask<ResolvedTenant?> ResolveByPublicIdAsync(string tenantPublicId, CancellationToken cancellationToken);
}
