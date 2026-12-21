using Slotly.Api.Errors;
using Slotly.Api.Identity;
using Slotly.Api.RateLimiting;
using Slotly.Application.Tenancy;
using Slotly.Domain.Tenancy;
using Slotly.Infrastructure.Identity;
using Slotly.Infrastructure.Tenancy;

namespace Slotly.Api.Tenancy;

/// <summary>
/// The signup response: the new business's address and a signed-in session, so the browser goes straight
/// from the form to "Your booking page is live" (onboarding step 5) without a second login.
/// </summary>
public sealed record SignupResponse(
    string TenantId,
    string Slug,
    string BookingPageUrl,
    string OwnerUserId,
    DateTime TrialEndsAtUtc,
    int ServiceCount,
    TokenResponse Session);

/// <summary>
/// Self-serve signup (FR-1.1). Anonymous, on platform hosts only (a tenant's own subdomain is not a place
/// to create another tenant), and rate-limited per client address.
/// </summary>
public static class SignupEndpoints
{
    public static IEndpointRouteBuilder MapSignupEndpoints(this IEndpointRouteBuilder app)
    {
        var signup = app.MapGroup("/api/signup").AllowAnonymous().WithTags("Signup")
            .RequireRateLimiting(TenantRateLimitingSetup.SignupPolicy);

        signup.MapPost("/", SignupAsync)
            .WithSummary("Create a business: tenant, location, starter services for its type, hours, policies, templates, owner and a 14-day trial.");

        signup.MapGet("/slug-availability", async (string? slug, HttpContext http, TenantProvisioningService provisioning, CancellationToken ct) =>
                OnPlatformHost(http) ? TypedResults.Ok(await provisioning.CheckSlugAsync(slug, ct)) : ApiProblems.NotFound())
            .WithSummary("Whether a booking address is valid and free, for the signup form as the owner types.");

        return app;
    }

    private static async Task<IResult> SignupAsync(
        SignupRequest body,
        HttpContext http,
        TenantProvisioningService provisioning,
        TenantScopeRunner tenantScope,
        TenantHostClassifier hosts,
        TimeProvider clock,
        CancellationToken ct)
    {
        if (!OnPlatformHost(http))
        {
            return ApiProblems.NotFound();
        }

        var result = await provisioning.ProvisionAsync(body, ct);
        if (!result.IsOk)
        {
            return ApiProblems.From(result);
        }

        var tenant = result.Value!;

        // Sign the owner in, inside the new tenant's own scope, through the ordinary sign-in path.
        var login = await tenantScope.RunAsync(tenant.TenantId, sp => sp.GetRequiredService<TenantAuthService>()
            .LoginAsync(tenant.TenantPublicId, tenant.OwnerEmail, body.Password, AuthEndpoints.RemoteIp(http), ct));
        if (!login.IsOk)
        {
            throw new InvalidOperationException("A just-provisioned owner could not sign in.");
        }

        var response = new SignupResponse(
            tenant.TenantPublicId,
            tenant.Slug,
            hosts.BookingPageUrl(tenant.Slug),
            tenant.OwnerUserPublicId,
            tenant.TrialEndsAtUtc,
            tenant.ServiceCount,
            BrowserSession.Deliver(http, TokenResponse.From(login.Value!, clock.GetUtcNow())));

        return TypedResults.Created(response.BookingPageUrl, response);
    }

    private static bool OnPlatformHost(HttpContext http) =>
        http.GetTenantResolution() is { Tenant: null, Host.Kind: HostKind.Platform };
}
