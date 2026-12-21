using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Slotly.Api.Identity;
using Slotly.Domain.Identity;
using Slotly.Infrastructure.Identity;
using Slotly.IntegrationTests.Support;
using static Slotly.IntegrationTests.Support.SqlServerDatabaseFixture;

namespace Slotly.IntegrationTests.TenantIsolation;

/// <summary>
/// Layer 4 cases for the identity endpoints (BR-01). Authenticated as Tenant A's OWNER (every
/// permission), every test reaches for Tenant B's users, roles and invitations. Each must be a 404 that
/// changes nothing, never a 403.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class IdentityIsolationTests(SqlServerDatabaseFixture db, SlotlyApiFixture fixture) : IClassFixture<SlotlyApiFixture>
{
    private const string Host = SlotlyApiFactory.DashboardHost;

    private readonly SlotlyApiFactory _api = fixture.Api;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<string> OwnerOfA() => (await _api.LoginAsync(TenantASlug, db.OwnerOfA.Email, db.OwnerOfA.Password, Ct)).AccessToken;

    [Fact]
    public async Task Listing_users_as_A_returns_only_A_users()
    {
        using var response = await _api.SendAsync(HttpMethod.Get, Host, "/api/users", bearer: await OwnerOfA(), ct: Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var users = (await response.Content.ReadFromJsonAsync<List<TeamMemberView>>(Ct))!;

        Assert.Contains(users, u => u.Id == db.OwnerOfA.PublicId);
        Assert.Contains(users, u => u.Id == db.SamAtA.PublicId);
        Assert.DoesNotContain(users, u => u.Id == db.SamAtB.PublicId || u.Id == db.OwnerOfB.PublicId || u.Id == db.StaffOfB.PublicId);
        Assert.Single(users, u => u.Email == SharedEmail); // the shared email appears once: A's account only
    }

    [Fact]
    public async Task Listing_roles_as_A_returns_only_A_roles()
    {
        using var response = await _api.SendAsync(HttpMethod.Get, Host, "/api/roles", bearer: await OwnerOfA(), ct: Ct);
        var roles = (await response.Content.ReadFromJsonAsync<List<RoleView>>(Ct))!;

        Assert.Contains(roles, r => r.Id == db.CustomRoleOfAPublicId);
        Assert.DoesNotContain(roles, r => r.Id == db.CustomRoleOfBPublicId);

        // System roles are per tenant too: A's "Staff" is not B's "Staff".
        await using var asB = db.CreateContext(db.TenantB);
        var bStaffRole = (await asB.Roles.SingleAsync(r => r.IsSystem && r.Name == SystemRoles.Staff, Ct)).PublicId;
        Assert.DoesNotContain(roles, r => r.Id == bStaffRole);
    }

    [Fact]
    public async Task Deactivating_B_user_as_A_returns_404_and_changes_nothing()
    {
        using var response = await _api.SendAsync(HttpMethod.Post, Host, $"/api/users/{db.StaffOfB.PublicId}/deactivate", bearer: await OwnerOfA(), ct: Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await using var asB = db.CreateContext(db.TenantB);
        Assert.True((await asB.TenantUsers.SingleAsync(u => u.Id == db.StaffOfB.Id, Ct)).IsActive);
    }

    [Fact]
    public async Task Deactivating_B_account_with_the_shared_email_as_A_returns_404()
    {
        using var response = await _api.SendAsync(HttpMethod.Post, Host, $"/api/users/{db.SamAtB.PublicId}/deactivate", bearer: await OwnerOfA(), ct: Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await using var asB = db.CreateContext(db.TenantB);
        Assert.True((await asB.TenantUsers.SingleAsync(u => u.Id == db.SamAtB.Id, Ct)).IsActive);
    }

    [Fact]
    public async Task Deleting_B_role_as_A_returns_404_and_deletes_nothing()
    {
        using var response = await _api.SendAsync(HttpMethod.Delete, Host, $"/api/roles/{db.CustomRoleOfBPublicId}", bearer: await OwnerOfA(), ct: Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await using var asB = db.CreateContext(db.TenantB);
        Assert.True(await asB.Roles.AnyAsync(r => r.PublicId == db.CustomRoleOfBPublicId, Ct));
    }

    [Fact]
    public async Task Inviting_into_B_role_as_A_returns_404_and_issues_nothing()
    {
        var email = $"crossover-{Guid.NewGuid():N}@nadia.example";
        using var response = await _api.SendAsync(HttpMethod.Post, Host, "/api/invitations", bearer: await OwnerOfA(),
            json: new InviteRequest(email, db.CustomRoleOfBPublicId), ct: Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await using var asA = db.CreateContext(db.TenantA);
        await using var asB = db.CreateContext(db.TenantB);
        Assert.False(await asA.TenantInvitations.AnyAsync(i => i.Email == email, Ct));
        Assert.False(await asB.TenantInvitations.AnyAsync(i => i.Email == email, Ct));
    }

    [Fact]
    public async Task An_A_invitation_token_cannot_be_redeemed_on_B_host()
    {
        using var invited = await _api.SendAsync(HttpMethod.Post, Host, "/api/invitations", bearer: await OwnerOfA(),
            json: new InviteRequest($"hop-{Guid.NewGuid():N}@nadia.example", db.CustomRoleOfAPublicId), ct: Ct);
        var invitation = (await invited.Content.ReadFromJsonAsync<InvitationIssued>(Ct))!;

        using var response = await _api.SendAsync(HttpMethod.Post, SlotlyApiFactory.SubdomainOf(TenantBSlug), "/api/auth/invitations/accept",
            json: new AcceptInvitationRequest(invitation.Token, "Hop", "Er", "a-brand-new-password"), ct: Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await using var asB = db.CreateContext(db.TenantB);
        Assert.False(await asB.TenantUsers.AnyAsync(u => u.Email == invitation.Email, Ct));
    }

    [Fact]
    public async Task The_database_refuses_a_role_assignment_that_joins_A_user_to_B_role()
    {
        // Layer below the application: the composite (TenantId, RoleId) foreign key. Interceptor and
        // filter are bypassed on purpose by writing the row's TenantId as A while the role is B's.
        await using var asA = db.CreateContext(db.TenantA);
        await using var asB = db.CreateContext(db.TenantB);
        var roleOfB = await asB.Roles.SingleAsync(r => r.PublicId == db.CustomRoleOfBPublicId, Ct);
        var userOfA = await asA.TenantUsers.Include(u => u.Roles).SingleAsync(u => u.Id == db.StaffOfA.Id, Ct);

        asA.Entry(roleOfB).State = EntityState.Unchanged; // attach B's role to A's context
        userOfA.AssignRole(roleOfB);

        var ex = await Record.ExceptionAsync(() => asA.SaveChangesAsync(Ct));
        Assert.NotNull(ex); // the interceptor or the database: either way, nothing is written

        await using var check = db.CreateContext(db.TenantA);
        Assert.False(await check.TenantUserRoles.AnyAsync(r => r.TenantUserId == db.StaffOfA.Id && r.RoleId == roleOfB.Id, Ct));
    }
}
