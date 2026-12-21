using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Slotly.Api.Identity;
using Slotly.Domain.Identity;
using Slotly.Infrastructure.Identity;
using Slotly.IntegrationTests.Support;
using static Slotly.IntegrationTests.Support.SqlServerDatabaseFixture;

namespace Slotly.IntegrationTests.Identity;

/// <summary>
/// Tenant-scoped roles and permission policies (FR-10, FR-9.6): system roles, custom roles, no
/// privilege escalation through roles or invitations, and the Staff role's "own only" scope.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class PermissionPolicyTests(SqlServerDatabaseFixture db, SlotlyApiFixture fixture) : IClassFixture<SlotlyApiFixture>
{
    private const string Host = SlotlyApiFactory.DashboardHost;

    private readonly SlotlyApiFactory _api = fixture.Api;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<string> TokenFor(SeededUser user) =>
        (await _api.LoginAsync(user.TenantId == db.TenantA ? TenantASlug : TenantBSlug, user.Email, user.Password, Ct)).AccessToken;

    private async Task<MeResponse> MeAsync(string token)
    {
        using var response = await _api.SendAsync(HttpMethod.Get, Host, "/api/me", bearer: token, ct: Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<MeResponse>(Ct))!;
    }

    [Fact]
    public async Task Staff_cannot_list_the_team_while_manager_and_owner_can()
    {
        using var staff = await _api.SendAsync(HttpMethod.Get, Host, "/api/users", bearer: await TokenFor(db.StaffOfA), ct: Ct);
        using var manager = await _api.SendAsync(HttpMethod.Get, Host, "/api/users", bearer: await TokenFor(db.ManagerOfA), ct: Ct);
        using var owner = await _api.SendAsync(HttpMethod.Get, Host, "/api/users", bearer: await TokenFor(db.OwnerOfA), ct: Ct);

        Assert.Equal(HttpStatusCode.Forbidden, staff.StatusCode);
        Assert.Equal("permission.missing", await staff.ProblemCodeAsync(Ct));
        Assert.Equal(HttpStatusCode.OK, manager.StatusCode);
        Assert.Equal(HttpStatusCode.OK, owner.StatusCode);
    }

    [Fact]
    public async Task Manager_cannot_manage_roles_or_deactivate_users()
    {
        var token = await TokenFor(db.ManagerOfA);

        using var createRole = await _api.SendAsync(HttpMethod.Post, Host, "/api/roles", bearer: token,
            json: new CreateRoleRequest("Manager's own role", null, [Permissions.CalendarViewAll]), ct: Ct);
        using var deactivate = await _api.SendAsync(HttpMethod.Post, Host, $"/api/users/{db.StaffOfA.PublicId}/deactivate", bearer: token, ct: Ct);

        Assert.Equal(HttpStatusCode.Forbidden, createRole.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deactivate.StatusCode);
    }

    [Fact]
    public async Task Staff_sees_only_their_own_calendar_bookings_and_customers()
    {
        var me = await MeAsync(await TokenFor(db.StaffOfA));

        Assert.Equal(
            new[] { Permissions.BookingsViewOwn, Permissions.CalendarViewOwn, Permissions.CustomersViewOwn }.Order(StringComparer.Ordinal),
            me.Permissions);
        Assert.Equal(new StaffScopeResponse("own", "own", "own"), me.StaffScope);
        Assert.Equal([SystemRoles.Staff], me.Roles);
    }

    [Fact]
    public async Task A_staff_login_not_linked_to_a_bookable_staff_member_sees_nothing_rather_than_everything()
    {
        var me = await MeAsync(await TokenFor(db.UnlinkedStaffOfA));

        Assert.Equal(new StaffScopeResponse("none", "none", "none"), me.StaffScope);
    }

    [Fact]
    public async Task Owner_and_manager_see_everything()
    {
        Assert.Equal(new StaffScopeResponse("all", "all", "all"), (await MeAsync(await TokenFor(db.OwnerOfA))).StaffScope);
        Assert.Equal(new StaffScopeResponse("all", "all", "all"), (await MeAsync(await TokenFor(db.ManagerOfA))).StaffScope);
    }

    [Fact]
    public async Task A_tenant_can_define_a_custom_role_and_it_exists_only_at_that_tenant()
    {
        var name = $"Receptionist {Guid.NewGuid():N}"[..30];
        using var created = await _api.SendAsync(HttpMethod.Post, Host, "/api/roles", bearer: await TokenFor(db.OwnerOfA),
            json: new CreateRoleRequest(name, "Front desk", [Permissions.CalendarViewAll, Permissions.BookingsManage]), ct: Ct);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var role = (await created.Content.ReadFromJsonAsync<RoleView>(Ct))!;
        Assert.False(role.IsSystem);
        Assert.Equal([Permissions.BookingsManage, Permissions.CalendarViewAll], role.Permissions);

        await using var asA = db.CreateContext(db.TenantA);
        await using var asB = db.CreateContext(db.TenantB);
        Assert.True(await asA.Roles.AnyAsync(r => r.Name == name, Ct));
        Assert.False(await asB.Roles.AnyAsync(r => r.Name == name, Ct));

        // B may use the same name for its own role.
        using var atB = await _api.SendAsync(HttpMethod.Post, Host, "/api/roles", bearer: await TokenFor(db.OwnerOfB),
            json: new CreateRoleRequest(name, null, [Permissions.CalendarViewAll]), ct: Ct);
        Assert.Equal(HttpStatusCode.Created, atB.StatusCode);
    }

    [Fact]
    public async Task A_custom_role_cannot_reuse_a_system_role_name()
    {
        using var response = await _api.SendAsync(HttpMethod.Post, Host, "/api/roles", bearer: await TokenFor(db.OwnerOfA),
            json: new CreateRoleRequest("owner", null, [Permissions.CalendarViewAll]), ct: Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("role.name_reserved", await response.ProblemCodeAsync(Ct));
    }

    [Fact]
    public async Task No_escalation_an_admin_cannot_create_a_role_with_a_permission_they_lack()
    {
        // Admin holds everything except billing.manage.
        using var response = await _api.SendAsync(HttpMethod.Post, Host, "/api/roles", bearer: await TokenFor(db.AdminOfA),
            json: new CreateRoleRequest("Billing helper", null, [Permissions.BillingManage]), ct: Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("role.exceeds_your_permissions", await response.ProblemCodeAsync(Ct));
    }

    [Fact]
    public async Task System_roles_cannot_be_deleted()
    {
        var token = await TokenFor(db.OwnerOfA);
        string staffRoleId;
        await using (var asA = db.CreateContext(db.TenantA))
        {
            staffRoleId = (await asA.Roles.SingleAsync(r => r.IsSystem && r.Name == SystemRoles.Staff, Ct)).PublicId;
        }

        using var system = await _api.SendAsync(HttpMethod.Delete, Host, $"/api/roles/{staffRoleId}", bearer: token, ct: Ct);
        Assert.Equal(HttpStatusCode.BadRequest, system.StatusCode);
        Assert.Equal("role.system_immutable", await system.ProblemCodeAsync(Ct));
    }

    // ------------------------------------------------------------------------------------------
    // Invitations
    // ------------------------------------------------------------------------------------------

    [Fact]
    public async Task An_invitation_stores_only_a_hash_and_can_be_accepted_exactly_once()
    {
        var email = $"new-{Guid.NewGuid():N}@nadia.example";
        using var invited = await _api.SendAsync(HttpMethod.Post, Host, "/api/invitations", bearer: await TokenFor(db.OwnerOfA),
            json: new InviteRequest(email, db.CustomRoleOfAPublicId), ct: Ct);
        Assert.Equal(HttpStatusCode.Created, invited.StatusCode);
        var invitation = (await invited.Content.ReadFromJsonAsync<InvitationIssued>(Ct))!;

        await using (var asA = db.CreateContext(db.TenantA))
        {
            var stored = await asA.TenantInvitations.SingleAsync(i => i.PublicId == invitation.Id, Ct);
            Assert.Equal(TenantScopedToken.Hash(invitation.Token), stored.TokenHash);
            Assert.InRange(stored.ExpiresAtUtc - DateTime.UtcNow, TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1), TimeSpan.FromDays(7));
        }

        var accept = new AcceptInvitationRequest(invitation.Token, "New", "Person", "a-brand-new-password");
        using var accepted = await _api.SendAsync(HttpMethod.Post, Host, "/api/auth/invitations/accept", json: accept, ct: Ct);
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);

        using var again = await _api.SendAsync(HttpMethod.Post, Host, "/api/auth/invitations/accept", json: accept, ct: Ct);
        Assert.NotEqual(HttpStatusCode.Created, again.StatusCode);

        // The new account signs in at A, with the invited role.
        var me = await MeAsync((await _api.LoginAsync(TenantASlug, email, "a-brand-new-password", Ct)).AccessToken);
        Assert.Equal(["Front desk (A)"], me.Roles);
        Assert.Equal([Permissions.CalendarViewAll], me.Permissions);
    }

    [Fact]
    public async Task An_expired_invitation_cannot_be_accepted()
    {
        string token;
        await using (var asA = db.CreateContext(db.TenantA))
        {
            var role = await asA.Roles.Include(r => r.Permissions).SingleAsync(r => r.PublicId == db.CustomRoleOfAPublicId, Ct);
            var issued = TenantInvitation.Issue(db.TenantAPublicId, $"late-{Guid.NewGuid():N}@nadia.example", role, null, DateTimeOffset.UtcNow - TimeSpan.FromDays(8));
            asA.TenantInvitations.Add(issued.Invitation);
            await asA.SaveChangesAsync(Ct);
            token = issued.Token;
        }

        using var response = await _api.SendAsync(HttpMethod.Post, Host, "/api/auth/invitations/accept",
            json: new AcceptInvitationRequest(token, "Too", "Late", "a-brand-new-password"), ct: Ct);

        Assert.NotEqual(HttpStatusCode.Created, response.StatusCode);
        Assert.True((int)response.StatusCode is >= 400 and < 500);
    }

    [Fact]
    public async Task Nobody_can_be_invited_as_owner_and_an_admin_cannot_invite_above_their_permissions()
    {
        string ownerRoleId;
        await using (var asA = db.CreateContext(db.TenantA))
        {
            ownerRoleId = (await asA.Roles.SingleAsync(r => r.IsSystem && r.Name == SystemRoles.Owner, Ct)).PublicId;
        }

        using var asOwner = await _api.SendAsync(HttpMethod.Post, Host, "/api/invitations", bearer: await TokenFor(db.OwnerOfA),
            json: new InviteRequest($"x-{Guid.NewGuid():N}@nadia.example", ownerRoleId), ct: Ct);
        Assert.Equal(HttpStatusCode.BadRequest, asOwner.StatusCode);
        Assert.Equal("invitation.owner_role", await asOwner.ProblemCodeAsync(Ct));

        var billingRole = await db.CreateCustomRoleAsync(db.TenantA, $"Billing {Guid.NewGuid():N}"[..20], [Permissions.BillingManage]);
        using var asAdmin = await _api.SendAsync(HttpMethod.Post, Host, "/api/invitations", bearer: await TokenFor(db.AdminOfA),
            json: new InviteRequest($"y-{Guid.NewGuid():N}@nadia.example", billingRole), ct: Ct);
        Assert.Equal(HttpStatusCode.BadRequest, asAdmin.StatusCode);
        Assert.Equal("role.exceeds_your_permissions", await asAdmin.ProblemCodeAsync(Ct));
    }
}
