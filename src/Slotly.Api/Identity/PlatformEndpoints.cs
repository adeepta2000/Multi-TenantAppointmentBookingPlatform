using Slotly.Api.Errors;
using Slotly.Api.Observability;
using Slotly.Api.RateLimiting;
using Slotly.Api.Security;
using Slotly.Api.Tenancy;
using Slotly.Application.Abstractions.Identity;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Application.Tenancy;
using Slotly.Domain.Platform;
using Slotly.Infrastructure.Identity;
using Slotly.Infrastructure.Tenancy;
using Slotly.Shared.Ids;

namespace Slotly.Api.Identity;

public sealed record PlatformTokenResponse(string TokenType, string AccessToken, DateTime AccessTokenExpiresAtUtc);

public sealed record PlatformMeResponse(string Id, string? Email, string? Name, string? Role);

/// <summary>
/// <see cref="Reason"/> is required: typed by the platform user, at least 10 characters (BR-18).
/// <see cref="UserId"/> picks the tenant user to act as; the owner by default.
/// </summary>
public sealed record StartImpersonationRequest(string? Reason, string? UserId, int? DurationMinutes);

/// <summary>
/// Platform-staff routes. Platform tokens only (separate audience, type and key from tenant tokens),
/// and absent on tenant hosts. Every route here is marked as a platform route.
/// </summary>
public static class PlatformEndpoints
{
    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder app)
    {
        var platform = app.MapGroup("/api/platform").PlatformRoute().WithTags("Platform");

        platform.MapPost("/auth/login", LoginAsync)
            .AllowAnonymous()
            .RequireRateLimiting(TenantRateLimitingSetup.PlatformLoginPolicy)
            .WithSummary("Platform-staff sign-in. A 15-minute platform token; not refreshable.");

        platform.MapGet("/me", (HttpContext http, ICurrentUser user) => TypedResults.Ok(new PlatformMeResponse(
                user.PublicId!,
                http.User.FindFirst(SlotlyClaims.Email)?.Value,
                http.User.FindFirst(SlotlyClaims.Name)?.Value,
                http.User.FindFirst(SlotlyClaims.PlatformRole)?.Value)))
            .RequireAuthorization(SlotlyPolicies.Platform);

        platform.MapPost("/tenants/{tenantId}/impersonations", StartImpersonationAsync)
            .RequireAuthorization(SlotlyPolicies.PlatformImpersonate)
            .WithSummary("Start an audited, time-limited, non-destructive impersonation. Returns a tenant access token for the session.");

        platform.MapPost("/impersonations/{sessionId}/end", EndImpersonationAsync)
            .RequireAuthorization(SlotlyPolicies.PlatformImpersonate)
            .WithSummary("End an impersonation early. Its token stops working on its next request.");

        platform.MapPost("/tenants/{tenantId}/suspension", (string tenantId, LifecycleChangeRequest body, HttpContext http, CancellationToken ct) =>
                ChangeTenantLifecycleAsync(tenantId, body, "tenant.suspended", (l, c) => l.SuspendAsync(c), http, ct))
            .RequireAuthorization(SlotlyPolicies.PlatformSuperAdmin)
            .WithSummary("Suspend a business (BR-13): booking page closed, dashboard read-only, all data preserved. Audited; reason required.");

        platform.MapPost("/tenants/{tenantId}/reinstatement", (string tenantId, LifecycleChangeRequest body, HttpContext http, CancellationToken ct) =>
                ChangeTenantLifecycleAsync(tenantId, body, "tenant.reinstated", (l, c) => l.ReinstateAsync(c), http, ct))
            .RequireAuthorization(SlotlyPolicies.PlatformSuperAdmin)
            .WithSummary("Reinstate a suspended or cancelled business to Active. Audited; reason required.");

        return app;
    }

    /// <summary>
    /// Runs a lifecycle transition inside the target tenant's own scope (no filter is bypassed) and writes
    /// the platform audit entry, with the platform user's typed reason, before it acts.
    /// </summary>
    private static async Task<IResult> ChangeTenantLifecycleAsync(
        string tenantId,
        LifecycleChangeRequest body,
        string action,
        Func<TenantLifecycleService, CancellationToken, Task<TenantSettingsDto>> transition,
        HttpContext http,
        CancellationToken ct)
    {
        if (!PublicIds.IsValid(tenantId))
        {
            return ApiProblems.NotFound();
        }

        if (string.IsNullOrWhiteSpace(body.Reason) || body.Reason.Trim().Length < 10)
        {
            return ApiProblems.Problem(StatusCodes.Status400BadRequest, "Bad Request", "audit.reason_required", "Give a reason of at least 10 characters.");
        }

        var tenant = await http.RequestServices.GetRequiredService<ITenantResolver>().ResolveByPublicIdAsync(tenantId, ct);
        if (tenant is null)
        {
            return ApiProblems.NotFound();
        }

        var user = http.RequestServices.GetRequiredService<ICurrentUser>();
        await http.RequestServices.GetRequiredService<PlatformAuditWriter>().WriteAsync(
            PlatformAuditLog.Record(action, user.PlatformUserId, tenant.TenantId, null, body.Reason.Trim(), AuthEndpoints.RemoteIp(http), http.GetCorrelationId()),
            ct);

        var result = await http.RequestServices.GetRequiredService<TenantScopeRunner>()
            .RunAsync(tenant.TenantId, sp => transition(sp.GetRequiredService<TenantLifecycleService>(), ct));
        return TypedResults.Ok(new { status = result.Status.ToString() });
    }

    private static async Task<IResult> LoginAsync(LoginRequest body, HttpContext http, PlatformAuthService auth, CancellationToken ct)
    {
        var result = await auth.LoginAsync(body.Email, body.Password, AuthEndpoints.RemoteIp(http), http.GetCorrelationId(), ct);
        return result.IsOk
            ? TypedResults.Ok(new PlatformTokenResponse("Bearer", result.Value!.Token, result.Value.ExpiresAtUtc))
            : ApiProblems.InvalidCredentials();
    }

    private static async Task<IResult> StartImpersonationAsync(
        string tenantId,
        StartImpersonationRequest body,
        HttpContext http,
        ICurrentUser user,
        ImpersonationService impersonations,
        CancellationToken ct)
    {
        if (!PublicIds.IsValid(tenantId) || (body.UserId is not null && !PublicIds.IsValid(body.UserId)))
        {
            return ApiProblems.NotFound();
        }

        var result = await impersonations.StartAsync(
            user.PlatformUserId!.Value, tenantId, body.UserId, body.Reason, body.DurationMinutes, AuthEndpoints.RemoteIp(http), http.GetCorrelationId(), ct);

        return result.IsOk ? TypedResults.Created((string?)null, result.Value) : ApiProblems.From(result);
    }

    private static async Task<IResult> EndImpersonationAsync(string sessionId, HttpContext http, ICurrentUser user, ImpersonationService impersonations, CancellationToken ct)
    {
        if (!PublicIds.IsValid(sessionId))
        {
            return ApiProblems.NotFound();
        }

        var isSuperAdmin = http.User.HasClaim(SlotlyClaims.PlatformRole, nameof(PlatformRole.SuperAdmin));
        var result = await impersonations.EndAsync(
            sessionId, user.PlatformUserId, isSuperAdmin, "ended-by-platform-user", AuthEndpoints.RemoteIp(http), http.GetCorrelationId(), ct);

        return result.IsOk ? TypedResults.NoContent() : ApiProblems.From(result);
    }
}
