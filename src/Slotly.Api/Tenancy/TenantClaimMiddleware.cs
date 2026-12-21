using Microsoft.AspNetCore.Authentication;
using Slotly.Api.Errors;
using Slotly.Api.Security;
using Slotly.Application.Abstractions.Tenancy;

namespace Slotly.Api.Tenancy;

/// <summary>
/// Tenant resolution, step 4 and step 5, plus THE CRITICAL CHECK (spec §2.2), plus the audience wall
/// between tenant and platform credentials. Runs straight after authentication, so it only ever reads
/// claims from a token whose signature, issuer, audience, type and lifetime have been validated.
/// <list type="bullet">
/// <item>A bearer token was presented but failed validation (forged, tampered, expired, wrong key,
/// wrong type, ended impersonation) → 401, on every route, including anonymous ones. A bad credential is
/// never silently downgraded to anonymous.</item>
/// <item>A PLATFORM token anywhere but a platform route, or a TENANT token on a platform route → 401,
/// logged as a security event. (The authorization policies refuse both too; this is the first wall.)</item>
/// <item>Platform routes do not exist on tenant hosts (subdomains, custom domains) → 404.</item>
/// <item>A tenant was already resolved from the host or an API key, and the token's tenant claim is a
/// DIFFERENT tenant → 401, logged as a security event. Without this, a user authenticated for Tenant A
/// could send requests to Tenant B's subdomain and act inside B.</item>
/// <item>No tenant yet (dashboard at <c>app.slotly.io</c>) → the tenant comes from the token's claim (step 4).</item>
/// <item>Still no tenant and the endpoint is tenant-scoped → 404 (step 5). Platform routes continue.</item>
/// </list>
/// </summary>
public sealed class TenantClaimMiddleware(RequestDelegate next, ITenantResolver resolver, SecurityEvents security)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var feature = context.GetTenantResolution()
                      ?? throw new InvalidOperationException($"{nameof(TenantResolutionMiddleware)} must run before {nameof(TenantClaimMiddleware)}.");

        var endpoint = context.GetEndpoint();
        var platformRoute = endpoint?.Metadata.GetMetadata<PlatformRouteMetadata>() is not null;

        if (platformRoute && feature.Host.Kind is HostKind.Subdomain or HostKind.CustomDomain or HostKind.Unresolvable)
        {
            await ApiProblems.NotFound().ExecuteAsync(context);
            return;
        }

        if (BearerSchemeSelector.Select(context.Request) is { } scheme)
        {
            // The scheme explicitly: when an API key is also present, the token must still be validated
            // and matched, never shadowed by the key. (Cached per request: no second validation.)
            var auth = await context.AuthenticateAsync(scheme);
            if (!auth.Succeeded)
            {
                security.BearerTokenRejected(context, auth.Failure);
                await ApiProblems.WriteInvalidCredentialsAsync(context);
                return;
            }

            if (scheme == SlotlyAuthenticationSchemes.PlatformJwt)
            {
                // Platform staff are not tenant users: their token opens platform routes and nothing else.
                if (!platformRoute || feature.Tenant is not null)
                {
                    security.WrongAudienceForRoute(context, "Platform token", platformRoute ? "tenant-resolved" : "non-platform");
                    await ApiProblems.WriteInvalidCredentialsAsync(context);
                    return;
                }

                await next(context);
                return;
            }

            if (platformRoute)
            {
                security.WrongAudienceForRoute(context, "Tenant token", "platform");
                await ApiProblems.WriteInvalidCredentialsAsync(context);
                return;
            }

            var claimTenant = auth.Principal.FindFirst(SlotlyClaims.TenantPublicId)?.Value;

            if (feature.Tenant is { } resolved)
            {
                // THE CRITICAL CHECK. Compared by public id: the claim never carries internal keys.
                if (!string.Equals(claimTenant, resolved.PublicId, StringComparison.Ordinal))
                {
                    security.TenantCredentialMismatch(context, "JWT", claimTenant, resolved, feature.Source);
                    await ApiProblems.WriteInvalidCredentialsAsync(context);
                    return;
                }
            }
            else if (!feature.HostNamesUnknownTenant)
            {
                // Step 4: dashboard requests carry their tenant in the validated token.
                var tenant = claimTenant is null ? null : await resolver.ResolveByPublicIdAsync(claimTenant, context.RequestAborted);
                if (tenant is null)
                {
                    security.TokenTenantUnknown(context, claimTenant);
                    await ApiProblems.WriteInvalidCredentialsAsync(context);
                    return;
                }

                feature.Resolve(tenant, TenantSource.JwtClaim);
                context.RequestServices.GetRequiredService<ITenantContextSetter>().SetTenant(tenant.TenantId);
            }
        }

        // Step 5.
        if (feature.Tenant is null && endpoint?.Metadata.GetMetadata<RequiresTenantMetadata>() is not null)
        {
            await ApiProblems.NotFound().ExecuteAsync(context);
            return;
        }

        await next(context);
    }
}
