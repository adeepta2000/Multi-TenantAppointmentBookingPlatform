using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Application.Common;
using Slotly.Application.Identity;
using Slotly.Domain.Platform;
using Slotly.Infrastructure.Persistence;
using Slotly.Infrastructure.Tenancy;

namespace Slotly.Infrastructure.Identity;

public sealed record ImpersonationStarted(
    string SessionId,
    string AccessToken,
    DateTime ExpiresAtUtc,
    string TenantId,
    string TenantUserId,
    string TenantUserEmail);

/// <summary>A live impersonation, as checked on every request that carries an impersonation token.</summary>
public sealed record ActiveImpersonation(
    long SessionId,
    string SessionPublicId,
    long PlatformUserId,
    string PlatformUserPublicId,
    long TenantId,
    long TenantUserId,
    DateTime ExpiresAtUtc);

/// <summary>
/// Platform impersonation (BR-18, FR-11): a platform user acts inside one tenant as one of its users.
/// <list type="bullet">
/// <item>Requires a typed reason (<see cref="ImpersonationSession.MinReasonLength"/>+ characters).</item>
/// <item>Time-limited: at most <see cref="ImpersonationSession.MaxDuration"/>; the token expires with the
/// session and has no refresh token. Ending the session early kills the token on its next request.</item>
/// <item>Non-destructive: the token carries an impersonation claim that every tenant authorization
/// policy checks (see the API's ImpersonationRestriction requirement).</item>
/// <item>Audited: start, end, and every request made with the token go to PlatformAuditLogs.</item>
/// </list>
/// </summary>
public sealed class ImpersonationService(
    SlotlyDbContext db,
    ITenantResolver tenants,
    TenantScopeRunner tenantScopes,
    IAccessTokenIssuer tokens,
    TimeProvider clock,
    IdentitySecurityLog securityLog)
{
    public async Task<Result<ImpersonationStarted>> StartAsync(
        long platformUserId,
        string tenantPublicId,
        string? tenantUserPublicId,
        string? reason,
        int? durationMinutes,
        string? ipAddress,
        string? correlationId,
        CancellationToken ct)
    {
        var platformUser = await db.PlatformUsers.AsNoTracking().SingleOrDefaultAsync(p => p.Id == platformUserId, ct);
        if (platformUser is not { CanImpersonate: true })
        {
            return Result<ImpersonationStarted>.NotFound();
        }

        var tenant = await tenants.ResolveByPublicIdAsync(tenantPublicId, ct);
        if (tenant is null)
        {
            return Result<ImpersonationStarted>.NotFound();
        }

        // The target user is read inside the TARGET tenant's own scope, under its query filter.
        var target = await tenantScopes.RunAsync(tenant.TenantId, async sp =>
        {
            var tenantDb = sp.GetRequiredService<SlotlyDbContext>();
            var active = tenantDb.WithRoles().Where(u => u.IsActive);
            var user = tenantUserPublicId is null
                ? await active.Where(u => u.IsOwner).OrderBy(u => u.Id).FirstOrDefaultAsync(ct)
                : await active.SingleOrDefaultAsync(u => u.PublicId == tenantUserPublicId, ct);
            return user?.ToGrant();
        });

        if (target is null)
        {
            return Result<ImpersonationStarted>.NotFound();
        }

        var session = ImpersonationSession.Start(
            platformUserId,
            tenant.TenantId,
            target.Id,
            reason ?? string.Empty,
            durationMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null,
            ipAddress,
            clock.GetUtcNow());

        // The session and its audit entry commit together, or neither does.
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            db.ImpersonationSessions.Add(session);
            await db.SaveChangesAsync(ct);
            db.PlatformAuditLogs.Add(PlatformAuditLog.Record(
                PlatformAuditActions.ImpersonationStarted,
                platformUserId,
                tenant.TenantId,
                session.Id,
                $"As {target.PublicId} until {session.ExpiresAtUtc:O}. Reason: {session.Reason}",
                ipAddress,
                correlationId));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        var access = tokens.IssueTenantToken(new TenantAccessTokenRequest(
            tenant.PublicId,
            target.PublicId,
            target.Email,
            target.DisplayName,
            target.Roles,
            target.Permissions,
            new ImpersonationGrant(session.PublicId, platformUser.PublicId, session.ExpiresAtUtc)));

        securityLog.ImpersonationStarted(session.PublicId, platformUser.PublicId, tenant.TenantId, target.PublicId, session.ExpiresAtUtc);

        return Result<ImpersonationStarted>.Ok(new ImpersonationStarted(
            session.PublicId, access.Token, access.ExpiresAtUtc, tenant.PublicId, target.PublicId, target.Email));
    }

    /// <summary>
    /// Ends a session early. <paramref name="platformUserId"/> is the platform caller, who must own the
    /// session or be a SuperAdmin; null when the impersonation token itself ends its own session.
    /// </summary>
    public async Task<Result<bool>> EndAsync(
        string sessionPublicId,
        long? platformUserId,
        bool callerIsSuperAdmin,
        string reason,
        string? ipAddress,
        string? correlationId,
        CancellationToken ct)
    {
        var session = await db.ImpersonationSessions.SingleOrDefaultAsync(s => s.PublicId == sessionPublicId, ct);
        if (session is null || (platformUserId is { } caller && caller != session.PlatformUserId && !callerIsSuperAdmin))
        {
            return Result<bool>.NotFound();
        }

        if (!session.End(clock.GetUtcNow().UtcDateTime, reason))
        {
            return Result<bool>.Ok(false); // already ended or expired: idempotent
        }

        db.PlatformAuditLogs.Add(PlatformAuditLog.Record(
            PlatformAuditActions.ImpersonationEnded,
            platformUserId ?? session.PlatformUserId,
            session.TenantId,
            session.Id,
            $"Ended: {reason}",
            ipAddress,
            correlationId));
        await db.SaveChangesAsync(ct);

        securityLog.ImpersonationEnded(session.PublicId, session.TenantId, reason);
        return Result<bool>.Ok(true);
    }
}

/// <summary>
/// Checks, on every request carrying an impersonation token, that its session is still live: not ended,
/// not expired, and its platform user still active. Not cached, so ending a session takes effect on the
/// very next request. Runs in its own scope with no tenant, like tenant resolution, so the request's
/// DbContext is never built before the request's tenant is known.
/// </summary>
public sealed class ImpersonationSessionStore(IServiceScopeFactory scopes, TimeProvider clock)
{
    public async Task<ActiveImpersonation?> FindActiveAsync(string sessionPublicId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlotlyDbContext>();
        var now = clock.GetUtcNow().UtcDateTime;

        return await (from s in db.ImpersonationSessions.AsNoTracking()
                      join p in db.PlatformUsers on s.PlatformUserId equals p.Id
                      where s.PublicId == sessionPublicId && s.EndedAtUtc == null && s.ExpiresAtUtc > now && p.IsActive
                      select new ActiveImpersonation(s.Id, s.PublicId, p.Id, p.PublicId, s.TenantId, s.TenantUserId, s.ExpiresAtUtc))
            .SingleOrDefaultAsync(ct);
    }
}
