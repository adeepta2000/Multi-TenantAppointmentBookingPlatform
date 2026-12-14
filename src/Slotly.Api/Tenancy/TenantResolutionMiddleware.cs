using Slotly.Api.Errors;
using Slotly.Api.Security;
using Slotly.Application.Abstractions.Tenancy;

namespace Slotly.Api.Tenancy;

/// <summary>
/// Tenant resolution, steps 1-3 (spec §2.2). Runs BEFORE authentication, because the tenant decides
/// which user store and signing configuration apply.
/// <list type="number">
/// <item>Custom domain: <c>booking.nadiasalon.com</c> → verified TenantDomains row.</item>
/// <item>Subdomain: <c>nadia.slotly.app</c> → slug.</item>
/// <item><c>X-Api-Key</c> → key → tenant. If the host already resolved a tenant, the key must belong to
/// that same tenant, or the request is rejected (401, security event).</item>
/// </list>
/// Step 4 (JWT claim) and step 5 (no tenant → 404 for tenant routes) need the authenticated principal
/// and run in <see cref="TenantClaimMiddleware"/>, straight after authentication.
/// <para>Every lookup is cached (<see cref="ITenantResolver"/>): a warm request costs no database round trip.</para>
/// </summary>
public sealed class TenantResolutionMiddleware(
    RequestDelegate next,
    TenantHostClassifier classifier,
    ITenantResolver resolver,
    SecurityEvents security)
{
    public const string ApiKeyHeader = "X-Api-Key";

    public async Task InvokeAsync(HttpContext context)
    {
        var host = classifier.Classify(context.Request.Host.Host);
        var feature = new TenantResolutionFeature(host);
        context.Features.Set(feature);

        var ct = context.RequestAborted;

        // Steps 1 and 2. Mutually exclusive by host shape: see TenantHostClassifier.
        switch (host.Kind)
        {
            case HostKind.CustomDomain when await resolver.ResolveByCustomDomainAsync(host.Host!, ct) is { } byDomain:
                feature.Resolve(byDomain, TenantSource.CustomDomain);
                break;

            case HostKind.Subdomain when await resolver.ResolveBySlugAsync(host.Slug!, ct) is { } bySlug:
                feature.Resolve(bySlug, TenantSource.Subdomain);
                break;
        }

        // Step 3. A host that names an unknown tenant is authoritative: nothing else may supply one.
        if (!feature.HostNamesUnknownTenant && context.Request.Headers.TryGetValue(ApiKeyHeader, out var presented))
        {
            var keyTenant = presented.Count == 1 && !string.IsNullOrEmpty(presented[0])
                ? await resolver.ResolveByApiKeyAsync(presented[0]!, ct)
                : null;

            if (keyTenant is null)
            {
                security.InvalidApiKey(context);
                await ApiProblems.WriteInvalidCredentialsAsync(context);
                return;
            }

            if (feature.Tenant is { } hostTenant && hostTenant.TenantId != keyTenant.TenantId)
            {
                security.TenantCredentialMismatch(context, "API key", keyTenant.PublicId, hostTenant, feature.Source);
                await ApiProblems.WriteInvalidCredentialsAsync(context);
                return;
            }

            feature.ApiKeyVerified(keyTenant);
            if (feature.Tenant is null)
            {
                feature.Resolve(keyTenant, TenantSource.ApiKey);
            }
        }

        if (feature.Tenant is { } resolved)
        {
            context.RequestServices.GetRequiredService<ITenantContextSetter>().SetTenant(resolved.TenantId);
        }

        await next(context);
    }
}
