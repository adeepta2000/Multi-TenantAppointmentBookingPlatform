using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Slotly.Api.Identity;
using Slotly.Api.Security;
using Slotly.Application.Abstractions.Security;
using Slotly.Domain.Platform;
using Slotly.Infrastructure.Identity;
using Slotly.IntegrationTests.Support;
using static Slotly.IntegrationTests.Support.SqlServerDatabaseFixture;

namespace Slotly.IntegrationTests.Identity;

/// <summary>
/// Platform impersonation (BR-18): requires a typed reason, is time-limited, is visible (banner header),
/// is audit-logged on every request, and CANNOT perform destructive actions, enforced by the
/// impersonation claim that every tenant authorization policy checks.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class ImpersonationTests(SqlServerDatabaseFixture db, SlotlyApiFixture fixture) : IClassFixture<SlotlyApiFixture>
{
    private const string Host = SlotlyApiFactory.DashboardHost;
    private const string Reason = "Ticket #4821: customer cannot see Tuesday slots";

    private readonly SlotlyApiFactory _api = fixture.Api;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<HttpResponseMessage> StartAsync(string platformToken, string tenantPublicId, string? reason, string? userId = null, int? minutes = null) =>
        await _api.SendAsync(HttpMethod.Post, Host, $"/api/platform/tenants/{tenantPublicId}/impersonations", bearer: platformToken,
            json: new StartImpersonationRequest(reason, userId, minutes), ct: Ct);

    private async Task<ImpersonationStarted> StartOkAsync(SeededPlatformUser who, string tenantPublicId, string? userId = null)
    {
        using var response = await StartAsync(await _api.PlatformLoginAsync(who, Ct), tenantPublicId, Reason, userId);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<ImpersonationStarted>(Ct))!;
    }

    private static async Task<List<PlatformAuditLog>> AuditFor(SqlServerDatabaseFixture db, long sessionId)
    {
        await using var platform = db.CreateContext(tenantId: null);
        return await platform.PlatformAuditLogs.Where(a => a.ImpersonationSessionId == sessionId).OrderBy(a => a.Id).ToListAsync();
    }

    private static async Task<ImpersonationSession> SessionAsync(SqlServerDatabaseFixture db, string publicId)
    {
        await using var platform = db.CreateContext(tenantId: null);
        return await platform.ImpersonationSessions.SingleAsync(s => s.PublicId == publicId);
    }

    // ------------------------------------------------------------------------------------------
    // Starting
    // ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("because")]
    public async Task A_typed_reason_of_at_least_10_characters_is_required(string? reason)
    {
        using var response = await StartAsync(await _api.PlatformLoginAsync(db.SuperAdmin, Ct), db.TenantAPublicId, reason);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("impersonation.reason", await response.ProblemCodeAsync(Ct));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(61)]
    [InlineData(24 * 60)]
    public async Task The_duration_is_capped(int minutes)
    {
        using var response = await StartAsync(await _api.PlatformLoginAsync(db.SuperAdmin, Ct), db.TenantAPublicId, Reason, minutes: minutes);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("impersonation.duration", await response.ProblemCodeAsync(Ct));
    }

    [Fact]
    public async Task Starting_records_who_where_why_when_and_from_which_ip()
    {
        var started = await StartOkAsync(db.Support, db.TenantAPublicId);

        var session = await SessionAsync(db, started.SessionId);
        Assert.Equal(db.Support.Id, session.PlatformUserId);
        Assert.Equal(db.TenantA, session.TenantId);
        Assert.Equal(db.OwnerOfA.Id, session.TenantUserId); // the owner by default
        Assert.Equal(Reason, session.Reason);
        Assert.InRange(session.StartedAtUtc, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddSeconds(5));
        Assert.Equal(ImpersonationSession.DefaultDuration, session.ExpiresAtUtc - session.StartedAtUtc);
        Assert.Null(session.EndedAtUtc);
        Assert.Equal(SlotlyApiFactory.TestRemoteIp, session.IpAddress);

        var audit = await AuditFor(db, session.Id);
        var startRow = Assert.Single(audit, a => a.Action == PlatformAuditActions.ImpersonationStarted);
        Assert.Equal(db.Support.Id, startRow.PlatformUserId);
        Assert.Equal(db.TenantA, startRow.TenantId);
        Assert.Contains(Reason, startRow.Details, StringComparison.Ordinal);

        Assert.Contains(_api.Logs.Entries, e => e.Category == SecurityLog.Category && e.EventId.Id == SecurityLog.ImpersonationStartedId
                                                && e.Message.Contains(started.SessionId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_impersonation_token_is_a_tenant_token_that_expires_with_the_session()
    {
        var started = await StartOkAsync(db.SuperAdmin, db.TenantAPublicId, db.StaffOfA.PublicId);
        var jwt = AuthClient.Read(started.AccessToken);

        Assert.Equal(SlotlyTokenTypes.Tenant, jwt.Typ);
        Assert.Equal(db.TenantAPublicId, jwt.GetClaim(SlotlyClaims.TenantPublicId).Value);
        Assert.Equal(db.StaffOfA.PublicId, jwt.Subject);
        Assert.Equal(started.SessionId, jwt.GetClaim(SlotlyClaims.ImpersonationSession).Value);
        Assert.Equal(db.SuperAdmin.PublicId, jwt.GetClaim(SlotlyClaims.ImpersonatedBy).Value);
        Assert.InRange(jwt.ValidTo, started.ExpiresAtUtc.AddSeconds(-2), started.ExpiresAtUtc.AddSeconds(2));
    }

    [Fact]
    public async Task A_tenant_token_cannot_start_an_impersonation()
    {
        var owner = await _api.LoginAsync(TenantASlug, db.OwnerOfA.Email, db.OwnerOfA.Password, Ct);

        using var response = await StartAsync(owner.AccessToken, db.TenantBPublicId, Reason);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Impersonating_a_user_who_belongs_to_another_tenant_is_not_found()
    {
        // Tenant A, but B's owner as the target user: the lookup runs under A's filter and finds nothing.
        using var response = await StartAsync(await _api.PlatformLoginAsync(db.SuperAdmin, Ct), db.TenantAPublicId, Reason, db.OwnerOfB.PublicId);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ------------------------------------------------------------------------------------------
    // Acting while impersonating
    // ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Reads_work_carry_the_banner_and_are_audited()
    {
        var started = await StartOkAsync(db.SuperAdmin, db.TenantAPublicId);

        using var me = await _api.SendAsync(HttpMethod.Get, Host, "/api/me", bearer: started.AccessToken, ct: Ct);
        using var users = await _api.SendAsync(HttpMethod.Get, Host, "/api/users", bearer: started.AccessToken, ct: Ct);

        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal(HttpStatusCode.OK, users.StatusCode);
        Assert.True(me.Headers.TryGetValues(ImpersonationAuditMiddleware.BannerHeader, out var banner));
        Assert.Contains(started.SessionId, Assert.Single(banner), StringComparison.Ordinal);

        var body = (await me.Content.ReadFromJsonAsync<MeResponse>(Ct))!;
        Assert.NotNull(body.Impersonation);
        Assert.Equal(started.SessionId, body.Impersonation!.SessionId);
        Assert.Equal(db.SuperAdmin.PublicId, body.Impersonation.ImpersonatedBy);

        var audit = await AuditFor(db, (await SessionAsync(db, started.SessionId)).Id);
        Assert.Contains(audit, a => a.Action == PlatformAuditActions.ImpersonationRequest && a.HttpMethod == "GET" && a.Path == "/api/me" && a.StatusCode == 200);
        Assert.Contains(audit, a => a.Action == PlatformAuditActions.ImpersonationRequest && a.Path == "/api/users" && a.StatusCode == 200);
        Assert.All(audit, a => Assert.Equal(db.SuperAdmin.Id, a.PlatformUserId));
    }

    [Fact]
    public async Task Destructive_actions_are_refused_even_with_the_permission_and_nothing_changes()
    {
        var started = await StartOkAsync(db.SuperAdmin, db.TenantAPublicId); // as the owner: holds every permission

        using var deleteRole = await _api.SendAsync(HttpMethod.Delete, Host, $"/api/roles/{db.CustomRoleOfAPublicId}", bearer: started.AccessToken, ct: Ct);
        using var deactivate = await _api.SendAsync(HttpMethod.Post, Host, $"/api/users/{db.StaffOfA.PublicId}/deactivate", bearer: started.AccessToken, ct: Ct);

        foreach (var response in new[] { deleteRole, deactivate })
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal(ImpersonationRestrictionRequirement.BlockedReason, await response.ProblemCodeAsync(Ct));
        }

        await using (var asA = db.CreateContext(db.TenantA))
        {
            Assert.True(await asA.Roles.AnyAsync(r => r.PublicId == db.CustomRoleOfAPublicId, Ct));
            Assert.True((await asA.TenantUsers.SingleAsync(u => u.Id == db.StaffOfA.Id, Ct)).IsActive);
        }

        var audit = await AuditFor(db, (await SessionAsync(db, started.SessionId)).Id);
        Assert.Equal(2, audit.Count(a => a.Action == PlatformAuditActions.ImpersonationDestructiveBlocked));
        Assert.Contains(audit, a => a.Action == PlatformAuditActions.ImpersonationRequest && a.HttpMethod == "DELETE" && a.StatusCode == 403);

        Assert.Contains(_api.Logs.Entries, e => e.Category == SecurityEvents.Category && e.EventId.Id == SecurityEvents.ImpersonationDestructiveBlockedId);
    }

    [Fact]
    public async Task The_same_owner_without_impersonation_can_perform_the_destructive_action()
    {
        // Control for the test above: the 403 comes from the impersonation claim, not from the permission.
        var roleId = await db.CreateCustomRoleAsync(db.TenantA, $"Temp {Guid.NewGuid():N}"[..20], [Slotly.Domain.Identity.Permissions.CalendarViewAll]);
        var owner = await _api.LoginAsync(TenantASlug, db.OwnerOfA.Email, db.OwnerOfA.Password, Ct);

        using var response = await _api.SendAsync(HttpMethod.Delete, Host, $"/api/roles/{roleId}", bearer: owner.AccessToken, ct: Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task An_impersonation_token_for_A_is_refused_on_B_host()
    {
        var started = await StartOkAsync(db.SuperAdmin, db.TenantAPublicId);

        using var response = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.SubdomainOf(TenantBSlug), "/api/probe-customers", bearer: started.AccessToken, ct: Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ------------------------------------------------------------------------------------------
    // Ending
    // ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Ending_the_session_kills_its_token_at_once_and_is_audited()
    {
        var platform = await _api.PlatformLoginAsync(db.SuperAdmin, Ct);
        using var startResponse = await StartAsync(platform, db.TenantAPublicId, Reason);
        var started = (await startResponse.Content.ReadFromJsonAsync<ImpersonationStarted>(Ct))!;

        using var end = await _api.SendAsync(HttpMethod.Post, Host, $"/api/platform/impersonations/{started.SessionId}/end", bearer: platform, ct: Ct);
        Assert.Equal(HttpStatusCode.NoContent, end.StatusCode);

        using var after = await _api.SendAsync(HttpMethod.Get, Host, "/api/me", bearer: started.AccessToken, ct: Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);

        var session = await SessionAsync(db, started.SessionId);
        Assert.NotNull(session.EndedAtUtc);
        Assert.Contains(await AuditFor(db, session.Id), a => a.Action == PlatformAuditActions.ImpersonationEnded);
    }

    [Fact]
    public async Task The_banner_can_end_the_session_from_inside_the_tenant()
    {
        var started = await StartOkAsync(db.SuperAdmin, db.TenantAPublicId);

        using var end = await _api.SendAsync(HttpMethod.Post, Host, "/api/me/impersonation/end", bearer: started.AccessToken, ct: Ct);
        Assert.Equal(HttpStatusCode.NoContent, end.StatusCode);

        using var after = await _api.SendAsync(HttpMethod.Get, Host, "/api/me", bearer: started.AccessToken, ct: Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    [Fact]
    public async Task An_expired_session_is_refused_even_though_the_token_signature_is_valid()
    {
        var started = await StartOkAsync(db.SuperAdmin, db.TenantAPublicId);

        await using (var platform = db.CreateContext(tenantId: null))
        {
            await platform.ImpersonationSessions
                .Where(s => s.PublicId == started.SessionId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAtUtc, DateTime.UtcNow.AddMinutes(-1)), Ct);
        }

        using var response = await _api.SendAsync(HttpMethod.Get, Host, "/api/me", bearer: started.AccessToken, ct: Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(_api.Logs.Entries, e => e.Category == SecurityEvents.Category && e.EventId.Id == SecurityEvents.ImpersonationSessionInactiveId);
    }
}
