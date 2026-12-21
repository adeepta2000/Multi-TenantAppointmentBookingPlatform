using System.Globalization;
using System.Security.Claims;
using Serilog.Context;
using Slotly.Api.Errors;
using Slotly.Api.Observability;
using Slotly.Api.Tenancy;
using Slotly.Application.Abstractions.Identity;
using Slotly.Domain.Platform;
using Slotly.Infrastructure.Identity;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Api.Security;

/// <summary>
/// Turns the validated principal into the request's <see cref="ICurrentUser"/>, checking the account is
/// still active (cached for a few seconds: a deactivated user is locked out within that window, not
/// when their token expires). Runs after tenant resolution, so a tenant user is looked up under the
/// request tenant's filter, and after the rate limiter, so throttled requests cost no lookup.
/// </summary>
public sealed class PrincipalMiddleware(RequestDelegate next, TenantUserStateCache tenantUsers, PlatformUserStateCache platformUsers)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var identity = context.User.Identity as ClaimsIdentity;
        if (identity is not { IsAuthenticated: true })
        {
            await next(context);
            return;
        }

        var setter = context.RequestServices.GetRequiredService<ICurrentUserSetter>();
        var subject = identity.FindFirst(SlotlyClaims.Subject)?.Value;

        switch (identity.AuthenticationType)
        {
            case SlotlyAuthenticationSchemes.TenantJwt when subject is not null && context.GetTenantResolution()?.Tenant is { } tenant:
            {
                var db = context.RequestServices.GetRequiredService<SlotlyDbContext>();
                var state = await tenantUsers.GetAsync(tenant.TenantId, subject, db, context.RequestAborted);
                var active = context.Items.TryGetValue(JwtAuthenticationSetup.ActiveImpersonationItem, out var item) ? item as ActiveImpersonation : null;

                if (state is not { IsActive: true }
                    || (identity.HasClaim(c => c.Type == SlotlyClaims.ImpersonationSession) && (active is null || active.TenantUserId != state.Id)))
                {
                    await ApiProblems.WriteInvalidCredentialsAsync(context);
                    return;
                }

                setter.SetTenantUser(
                    state.Id,
                    subject,
                    state.StaffMemberId,
                    identity.FindAll(SlotlyClaims.Permission).Select(c => c.Value),
                    active is null
                        ? null
                        : new ImpersonationInfo(active.SessionId, active.SessionPublicId, active.PlatformUserId, active.PlatformUserPublicId, active.ExpiresAtUtc));
                break;
            }

            case SlotlyAuthenticationSchemes.PlatformJwt when subject is not null:
            {
                var db = context.RequestServices.GetRequiredService<SlotlyDbContext>();
                var state = await platformUsers.GetAsync(subject, db, context.RequestAborted);

                // A demoted platform user loses the old role at once, not when the token expires.
                if (state is not { IsActive: true } || identity.FindFirst(SlotlyClaims.PlatformRole)?.Value != state.Role.ToString())
                {
                    await ApiProblems.WriteInvalidCredentialsAsync(context);
                    return;
                }

                setter.SetPlatformUser(state.Id, subject);
                break;
            }

            case ApiKeyAuthenticationHandler.SchemeName:
                setter.SetApiKey();
                break;

            default:
                // Authenticated, but not as anything this API knows how to scope: fail closed.
                await ApiProblems.WriteInvalidCredentialsAsync(context);
                return;
        }

        var user = context.RequestServices.GetRequiredService<ICurrentUser>();
        using (LogContext.PushProperty("UserId", user.PublicId))
        using (LogContext.PushProperty("ImpersonationSessionId", user.Impersonation?.SessionPublicId))
        {
            await next(context);
        }
    }
}

/// <summary>
/// BR-18: every request made with an impersonation token is audited and banner-flagged.
/// <list type="bullet">
/// <item>The audit entry is written AHEAD of the request: if it cannot be written, the request does not
/// run (fail closed). Its status code is filled in afterwards.</item>
/// <item>A refused destructive attempt gets an extra entry of its own.</item>
/// <item>Every response carries <see cref="BannerHeader"/> so the dashboard always shows the banner.</item>
/// </list>
/// </summary>
public sealed class ImpersonationAuditMiddleware(RequestDelegate next, PlatformAuditWriter audit)
{
    public const string BannerHeader = "X-Slotly-Impersonation";

    public async Task InvokeAsync(HttpContext context)
    {
        var user = context.RequestServices.GetRequiredService<ICurrentUser>();
        if (user.Impersonation is not { } impersonation)
        {
            await next(context);
            return;
        }

        var tenantId = context.GetTenantResolution()?.Tenant?.TenantId;
        var ip = context.Connection.RemoteIpAddress?.ToString();
        var correlationId = context.GetCorrelationId();

        context.Response.Headers[BannerHeader] = string.Create(
            CultureInfo.InvariantCulture,
            $"session={impersonation.SessionPublicId}; by={impersonation.PlatformUserPublicId}; expires={impersonation.ExpiresAtUtc:O}");

        var entryId = await audit.WriteAsync(
            PlatformAuditLog.Record(
                PlatformAuditActions.ImpersonationRequest,
                impersonation.PlatformUserId,
                tenantId,
                impersonation.SessionId,
                details: null,
                ip,
                correlationId,
                context.Request.Method,
                context.Request.Path.Value),
            context.RequestAborted);

        var status = StatusCodes.Status500InternalServerError;
        try
        {
            await next(context);
            status = context.Response.StatusCode;
        }
        finally
        {
            await audit.CompleteAsync(entryId, status, CancellationToken.None);

            if (context.Items.ContainsKey(ImpersonationRestrictionHandler.BlockedItem))
            {
                await audit.WriteAsync(
                    PlatformAuditLog.Record(
                        PlatformAuditActions.ImpersonationDestructiveBlocked,
                        impersonation.PlatformUserId,
                        tenantId,
                        impersonation.SessionId,
                        "Destructive action refused during impersonation",
                        ip,
                        correlationId,
                        context.Request.Method,
                        context.Request.Path.Value,
                        status),
                    CancellationToken.None);
            }
        }
    }
}
