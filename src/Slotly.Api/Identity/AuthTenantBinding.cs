using Slotly.Api.Security;
using Slotly.Api.Tenancy;
using Slotly.Application.Abstractions.Tenancy;

namespace Slotly.Api.Identity;

/// <summary>
/// Binds an anonymous authentication request (sign-in, refresh, sign-out, invitation acceptance) to
/// the tenant the request itself names: the slug in the sign-in route, or the tenant prefix of a
/// refresh or invitation token.
/// <list type="bullet">
/// <item>On a tenant host (subdomain, custom domain) or with an API key, the tenant is already resolved
/// and the request must name THE SAME tenant, or it is refused (logged as a credential mismatch).</item>
/// <item>On a platform host it becomes the request's tenant (<see cref="TenantSource.AuthRequest"/>).</item>
/// </list>
/// Handlers resolve their tenant-scoped services only AFTER binding, so every query they run is under
/// the right tenant's filter. Nothing here crosses tenants: the token is looked up within its tenant.
/// </summary>
internal static class AuthTenantBinding
{
    public static ResolvedTenant? Bind(HttpContext http, ResolvedTenant? named, string credential)
    {
        var feature = http.GetTenantResolution()
                      ?? throw new InvalidOperationException("Tenant resolution has not run.");

        if (feature.Tenant is { } resolved)
        {
            if (named is not null && named.TenantId != resolved.TenantId)
            {
                http.RequestServices.GetRequiredService<SecurityEvents>()
                    .TenantCredentialMismatch(http, credential, named.PublicId, resolved, feature.Source);
                return null;
            }

            return named is null ? null : resolved;
        }

        if (named is null || feature.HostNamesUnknownTenant)
        {
            return null;
        }

        feature.Resolve(named, TenantSource.AuthRequest);
        http.RequestServices.GetRequiredService<ITenantContextSetter>().SetTenant(named.TenantId);
        return named;
    }
}
