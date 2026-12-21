using Slotly.Application.Abstractions.Tenancy;

namespace Slotly.Api.Tenancy;

public enum TenantSource
{
    None,
    CustomDomain,
    Subdomain,
    ApiKey,
    JwtClaim,

    /// <summary>
    /// Named by an anonymous authentication request itself: the tenant slug in a sign-in route, or the
    /// tenant prefix of a refresh or invitation token. Only ever bound on a platform host; on a tenant
    /// host the host's tenant wins and the request must name the same one.
    /// </summary>
    AuthRequest,
}

/// <summary>
/// Per-request record of how (and whether) the tenant was resolved. Set by
/// <see cref="TenantResolutionMiddleware"/>, completed by <see cref="TenantClaimMiddleware"/>, read by
/// the rate limiter and diagnostics. The tenant context itself (<see cref="ITenantContext"/>) is what
/// data access reads; this feature never replaces it.
/// </summary>
public sealed class TenantResolutionFeature(HostClassification host)
{
    public HostClassification Host { get; } = host;

    public ResolvedTenant? Tenant { get; private set; }

    public TenantSource Source { get; private set; }

    /// <summary>
    /// The tenant of the <c>X-Api-Key</c> presented with this request, once the key has been verified
    /// (hash, revocation, expiry). The API-key authentication scheme builds its principal from this.
    /// </summary>
    public ResolvedTenant? ApiKeyTenant { get; private set; }

    /// <summary>
    /// The host names a tenant (a subdomain or custom domain shape) that does not exist. The host is
    /// then authoritative: no other credential may supply a tenant for this request, so tenant routes 404.
    /// </summary>
    public bool HostNamesUnknownTenant =>
        Tenant is null && Host.Kind is HostKind.Subdomain or HostKind.CustomDomain;

    internal void ApiKeyVerified(ResolvedTenant tenant) => ApiKeyTenant = tenant;

    internal void Resolve(ResolvedTenant tenant, TenantSource source)
    {
        if (Tenant is not null)
        {
            throw new InvalidOperationException("The request tenant is already resolved.");
        }

        Tenant = tenant;
        Source = source;
    }
}

public static class TenantResolutionHttpContextExtensions
{
    public static TenantResolutionFeature? GetTenantResolution(this HttpContext context) =>
        context.Features.Get<TenantResolutionFeature>();
}

/// <summary>Marks an endpoint as tenant-scoped: with no resolved tenant it returns 404 (spec §2.2 step 5).</summary>
public sealed class RequiresTenantMetadata
{
    public static readonly RequiresTenantMetadata Instance = new();

    private RequiresTenantMetadata()
    {
    }
}

/// <summary>
/// Marks an endpoint as a PLATFORM route: platform-token only, and absent (404) on tenant hosts.
/// </summary>
public sealed class PlatformRouteMetadata
{
    public static readonly PlatformRouteMetadata Instance = new();

    private PlatformRouteMetadata()
    {
    }
}

public static class RequiresTenantEndpointExtensions
{
    public static TBuilder RequireTenant<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(RequiresTenantMetadata.Instance);

    public static TBuilder PlatformRoute<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(PlatformRouteMetadata.Instance);
}
