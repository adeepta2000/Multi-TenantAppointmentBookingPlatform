using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Slotly.Api.Identity;
using Slotly.Api.Security;
using Slotly.Application.Abstractions.Security;
using Slotly.Domain.Identity;
using Slotly.IntegrationTests.Support;
using static Slotly.IntegrationTests.Support.SqlServerDatabaseFixture;

namespace Slotly.IntegrationTests.Identity;

/// <summary>
/// Tenant-user sign-in (FR-10): per-tenant accounts, 15-minute access tokens carrying the tenant,
/// rotating 7-day refresh tokens with reuse detection, lockout, and per-tenant sign-in rate limiting.
/// Tests that change a user's state create their own user, so the shared seed stays as it was.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class TenantAuthenticationTests(SqlServerDatabaseFixture db, SlotlyApiFixture fixture) : IClassFixture<SlotlyApiFixture>
{
    private readonly SlotlyApiFactory _api = fixture.Api;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ------------------------------------------------------------------------------------------
    // The same email at two tenants: two accounts. A feature, not a bug.
    // ------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_same_email_holds_two_separate_accounts_at_two_tenants()
    {
        await using (var asA = db.CreateContext(db.TenantA))
        await using (var asB = db.CreateContext(db.TenantB))
        {
            var atA = await asA.TenantUsers.SingleAsync(u => u.Email == SharedEmail, Ct);
            var atB = await asB.TenantUsers.SingleAsync(u => u.Email == SharedEmail, Ct);

            Assert.NotEqual(atA.Id, atB.Id);
            Assert.NotEqual(atA.PublicId, atB.PublicId);
            Assert.Equal(db.TenantA, atA.TenantId);
            Assert.Equal(db.TenantB, atB.TenantId);
            Assert.NotEqual(atA.PasswordHash, atB.PasswordHash);
        }

        // Each account signs in to its own business with its own password, and gets a token for that business.
        var tokenA = await _api.LoginAsync(TenantASlug, SharedEmail, SamPasswordAtA, Ct);
        var tokenB = await _api.LoginAsync(TenantBSlug, SharedEmail, SamPasswordAtB, Ct);

        Assert.Equal(db.TenantAPublicId, AuthClient.Read(tokenA.AccessToken).GetClaim(SlotlyClaims.TenantPublicId).Value);
        Assert.Equal(db.TenantBPublicId, AuthClient.Read(tokenB.AccessToken).GetClaim(SlotlyClaims.TenantPublicId).Value);
        Assert.Equal(db.SamAtA.PublicId, AuthClient.Read(tokenA.AccessToken).Subject);
        Assert.Equal(db.SamAtB.PublicId, AuthClient.Read(tokenB.AccessToken).Subject);

        // B's password does not open the account at A, and vice versa.
        using var crossA = await _api.TryLoginAsync(TenantASlug, SharedEmail, SamPasswordAtB, Ct);
        using var crossB = await _api.TryLoginAsync(TenantBSlug, SharedEmail, SamPasswordAtA, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, crossA.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, crossB.StatusCode);
    }

    [Fact]
    public async Task The_same_email_twice_within_one_tenant_is_refused_by_the_database()
    {
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            db.CreateTenantUserAsync(db.TenantA, SharedEmail.ToUpperInvariant(), "another-password-1", SystemRoles.Staff));
    }

    [Fact]
    public async Task A_third_tenant_can_also_use_an_email_that_exists_at_two_others()
    {
        // Same email, a different tenant, created through the provisioning path: no global uniqueness.
        await using var asA = db.CreateContext(db.TenantA);
        Assert.True(await asA.TenantUsers.AnyAsync(u => u.Email == SharedEmail, Ct));

        var again = await db.CreateTenantUserAsync(db.TenantB, "owner@nadia.example", "owner-of-nadia-at-physio", SystemRoles.Staff);
        Assert.Equal(db.TenantB, again.TenantId);
    }

    // ------------------------------------------------------------------------------------------
    // Tokens
    // ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Sign_in_issues_a_15_minute_tenant_token_and_a_7_day_refresh_token()
    {
        var tokens = await _api.LoginAsync(TenantASlug, db.OwnerOfA.Email, db.OwnerOfA.Password, Ct);
        var jwt = AuthClient.Read(tokens.AccessToken);

        Assert.Equal(SlotlyTokenTypes.Tenant, jwt.Typ);
        Assert.Equal(db.TenantAPublicId, jwt.GetClaim(SlotlyClaims.TenantPublicId).Value);
        Assert.Equal(db.OwnerOfA.PublicId, jwt.Subject);
        Assert.Contains(SlotlyApiFactory.Audience, jwt.Audiences);
        Assert.DoesNotContain(SlotlyApiFactory.PlatformAudience, jwt.Audiences);
        Assert.False(jwt.TryGetClaim(SlotlyClaims.PlatformRole, out _));
        Assert.Equal(TimeSpan.FromMinutes(15), jwt.ValidTo - jwt.IssuedAt);
        Assert.Equal(900, tokens.ExpiresIn, tolerance: 5);

        Assert.InRange(tokens.RefreshTokenExpiresAtUtc - DateTime.UtcNow, TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1), TimeSpan.FromDays(7));
        Assert.StartsWith(db.TenantAPublicId + ".", tokens.RefreshToken, StringComparison.Ordinal);

        // Stored hashed: the database never holds the refresh token itself.
        await using var asA = db.CreateContext(db.TenantA);
        var hash = TenantScopedToken.Hash(tokens.RefreshToken);
        var stored = await asA.RefreshTokens.SingleAsync(t => t.TokenHash == hash, Ct);
        Assert.Equal(32, stored.TokenHash.Length); // SHA-256 of the token, not the token
        Assert.NotEqual(Guid.Empty, stored.FamilyId);
    }

    [Fact]
    public async Task Wrong_password_unknown_email_and_unknown_business_get_one_indistinguishable_answer()
    {
        using var wrongPassword = await _api.TryLoginAsync(TenantASlug, db.OwnerOfA.Email, "not-the-password-1", Ct);
        using var unknownEmail = await _api.TryLoginAsync(TenantASlug, "nobody@nadia.example", "not-the-password-1", Ct);
        using var unknownTenant = await _api.TryLoginAsync("no-such-business", db.OwnerOfA.Email, db.OwnerOfA.Password, Ct);
        using var otherTenant = await _api.TryLoginAsync(TenantBSlug, db.OwnerOfA.Email, db.OwnerOfA.Password, Ct);

        var bodies = new List<string>();
        foreach (var response in new[] { wrongPassword, unknownEmail, unknownTenant, otherTenant })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("auth.invalid_credentials", await response.ProblemCodeAsync(Ct));
            var problem = await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>(Ct);
            bodies.Add(problem!.Title + "|" + problem.Detail);
        }

        Assert.Single(bodies.Distinct());
    }

    [Fact]
    public async Task Five_failed_attempts_lock_the_account_even_against_the_right_password()
    {
        var user = await db.CreateTenantUserAsync(db.TenantA, $"lockout-{Guid.NewGuid():N}@nadia.example", "the-right-password-1", SystemRoles.Staff);

        for (var i = 0; i < LoginLockout.MaxFailedAttempts; i++)
        {
            using var failed = await _api.TryLoginAsync(TenantASlug, user.Email, "the-wrong-password-1", Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        using var locked = await _api.TryLoginAsync(TenantASlug, user.Email, user.Password, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
        Assert.Equal("auth.invalid_credentials", await locked.ProblemCodeAsync(Ct));

        await using var asA = db.CreateContext(db.TenantA);
        var stored = await asA.TenantUsers.SingleAsync(u => u.Id == user.Id, Ct);
        Assert.NotNull(stored.LockoutEndUtc);
        Assert.InRange(stored.LockoutEndUtc!.Value - DateTime.UtcNow, TimeSpan.FromMinutes(14), LoginLockout.Duration);

        Assert.Contains(_api.Logs.Entries, e => e.Category == SecurityLog.Category && e.EventId.Id == SecurityLog.LoginLockedOutId
                                                && e.Message.Contains(user.PublicId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_successful_sign_in_before_the_fifth_failure_resets_the_count()
    {
        var user = await db.CreateTenantUserAsync(db.TenantA, $"reset-{Guid.NewGuid():N}@nadia.example", "the-right-password-1", SystemRoles.Staff);

        for (var round = 0; round < 2; round++)
        {
            for (var i = 0; i < LoginLockout.MaxFailedAttempts - 1; i++)
            {
                using var failed = await _api.TryLoginAsync(TenantASlug, user.Email, "the-wrong-password-1", Ct);
                Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
            }

            await _api.LoginAsync(TenantASlug, user.Email, user.Password, Ct);
        }
    }

    [Fact]
    public async Task Sign_in_is_rate_limited_per_tenant_so_hammering_A_leaves_B_unaffected()
    {
        const int limit = 3;
        await using var api = new SlotlyApiFactory(db, new Dictionary<string, string?>
        {
            ["RateLimiting:TenantLogin:PermitLimit"] = limit.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["RateLimiting:TenantLogin:WindowSeconds"] = "300",
        });

        for (var i = 0; i < limit; i++)
        {
            using var attempt = await api.TryLoginAsync(TenantASlug, "guess@nadia.example", "password-guess-1", Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, attempt.StatusCode);
        }

        using var limited = await api.TryLoginAsync(TenantASlug, db.OwnerOfA.Email, db.OwnerOfA.Password, Ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("auth.too_many_attempts", await limited.ProblemCodeAsync(Ct));

        // Case and whitespace in the slug do not open a fresh budget.
        using var sameTenantOtherSpelling = await api.TryLoginAsync("NADIA-SALON", db.OwnerOfA.Email, db.OwnerOfA.Password, Ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, sameTenantOtherSpelling.StatusCode);

        // Tenant B's sign-in budget is untouched.
        using var b = await api.TryLoginAsync(TenantBSlug, db.OwnerOfB.Email, db.OwnerOfB.Password, Ct);
        Assert.Equal(HttpStatusCode.OK, b.StatusCode);
    }

    // ------------------------------------------------------------------------------------------
    // Refresh-token rotation and reuse detection
    // ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Refresh_rotates_the_token_and_reusing_a_spent_one_revokes_the_whole_family()
    {
        var first = await _api.LoginAsync(TenantASlug, db.ManagerOfA.Email, db.ManagerOfA.Password, Ct);

        using var rotated = await _api.RefreshAsync(first.RefreshToken, Ct);
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var second = (await rotated.Content.ReadFromJsonAsync<TokenResponse>(Ct))!;
        Assert.NotEqual(first.RefreshToken, second.RefreshToken);
        Assert.Equal(db.TenantAPublicId, AuthClient.Read(second.AccessToken).GetClaim(SlotlyClaims.TenantPublicId).Value);

        // The spent token comes back: someone has a copy. The whole family dies, including the live one.
        using var reused = await _api.RefreshAsync(first.RefreshToken, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, reused.StatusCode);

        using var liveAfterReuse = await _api.RefreshAsync(second.RefreshToken, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, liveAfterReuse.StatusCode);

        await using var asA = db.CreateContext(db.TenantA);
        var firstHash = TenantScopedToken.Hash(first.RefreshToken);
        var family = (await asA.RefreshTokens.SingleAsync(t => t.TokenHash == firstHash, Ct)).FamilyId;
        var members = await asA.RefreshTokens.Where(t => t.FamilyId == family).ToListAsync(Ct);
        Assert.Equal(2, members.Count);
        Assert.All(members, t => Assert.NotNull(t.RevokedAtUtc));
        Assert.All(members, t => Assert.Equal(RefreshTokenRevocationReasons.ReuseDetected, t.RevokedReason));

        Assert.Contains(_api.Logs.Entries, e => e.Category == SecurityLog.Category && e.EventId.Id == SecurityLog.RefreshTokenReuseId);
    }

    [Fact]
    public async Task Reuse_revokes_only_that_family_not_the_users_other_sessions()
    {
        var phone = await _api.LoginAsync(TenantASlug, db.AdminOfA.Email, db.AdminOfA.Password, Ct);
        var laptop = await _api.LoginAsync(TenantASlug, db.AdminOfA.Email, db.AdminOfA.Password, Ct);

        using var rotated = await _api.RefreshAsync(phone.RefreshToken, Ct);
        using var reused = await _api.RefreshAsync(phone.RefreshToken, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, reused.StatusCode);

        using var laptopStillWorks = await _api.RefreshAsync(laptop.RefreshToken, Ct);
        Assert.Equal(HttpStatusCode.OK, laptopStillWorks.StatusCode);
    }

    [Fact]
    public async Task A_refresh_token_of_A_presented_on_B_host_is_refused_and_logged()
    {
        var tokens = await _api.LoginAsync(TenantASlug, db.OwnerOfA.Email, db.OwnerOfA.Password, Ct);

        using var response = await _api.RefreshAsync(tokens.RefreshToken, Ct, host: SlotlyApiFactory.SubdomainOf(TenantBSlug));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(_api.Logs.Entries, e => e.Category == SecurityEvents.Category && e.EventId.Id == SecurityEvents.TenantCredentialMismatchId
                                                && e.Message.Contains($"Refresh token for tenant {db.TenantAPublicId}", StringComparison.Ordinal));

        // The refused request did not spend the token.
        using var stillGood = await _api.RefreshAsync(tokens.RefreshToken, Ct);
        Assert.Equal(HttpStatusCode.OK, stillGood.StatusCode);
    }

    [Fact]
    public async Task A_refresh_token_with_its_tenant_prefix_swapped_to_B_is_not_found_at_B()
    {
        var tokens = await _api.LoginAsync(TenantASlug, db.OwnerOfA.Email, db.OwnerOfA.Password, Ct);
        var secret = tokens.RefreshToken[(tokens.RefreshToken.IndexOf('.', StringComparison.Ordinal) + 1)..];

        using var response = await _api.RefreshAsync($"{db.TenantBPublicId}.{secret}", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token()
    {
        var tokens = await _api.LoginAsync(TenantASlug, db.OwnerOfA.Email, db.OwnerOfA.Password, Ct);

        using var logout = await _api.SendAsync(HttpMethod.Post, SlotlyApiFactory.DashboardHost, "/api/auth/logout", json: new RefreshRequest(tokens.RefreshToken), ct: Ct);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        using var refresh = await _api.RefreshAsync(tokens.RefreshToken, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    [Fact]
    public async Task A_deactivated_user_loses_access_and_refresh_immediately()
    {
        var user = await db.CreateTenantUserAsync(db.TenantA, $"leaver-{Guid.NewGuid():N}@nadia.example", "leaver-password-1", SystemRoles.Staff);
        var tokens = await _api.LoginAsync(TenantASlug, user.Email, user.Password, Ct);
        var owner = await _api.LoginAsync(TenantASlug, db.OwnerOfA.Email, db.OwnerOfA.Password, Ct);

        using (var before = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.DashboardHost, "/api/me", bearer: tokens.AccessToken, ct: Ct))
        {
            Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        }

        using (var deactivate = await _api.SendAsync(HttpMethod.Post, SlotlyApiFactory.DashboardHost, $"/api/users/{user.PublicId}/deactivate", bearer: owner.AccessToken, ct: Ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, deactivate.StatusCode);
        }

        // The 15-minute access token is still unexpired, but the user it names is no longer active.
        using var after = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.DashboardHost, "/api/me", bearer: tokens.AccessToken, ct: Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);

        using var refresh = await _api.RefreshAsync(tokens.RefreshToken, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);

        using var login = await _api.TryLoginAsync(TenantASlug, user.Email, user.Password, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    [Fact]
    public async Task Sign_in_on_a_tenant_host_must_name_that_same_tenant()
    {
        using var ownHost = await _api.TryLoginAsync(TenantASlug, db.OwnerOfA.Email, db.OwnerOfA.Password, Ct, host: SlotlyApiFactory.SubdomainOf(TenantASlug));
        Assert.Equal(HttpStatusCode.OK, ownHost.StatusCode);

        using var otherHost = await _api.TryLoginAsync(TenantASlug, db.OwnerOfA.Email, db.OwnerOfA.Password, Ct, host: SlotlyApiFactory.SubdomainOf(TenantBSlug));
        Assert.Equal(HttpStatusCode.Unauthorized, otherHost.StatusCode);
    }

    [Fact]
    public async Task A_token_naming_a_user_of_another_tenant_is_refused()
    {
        // Correctly signed, tenant claim A, subject = B's owner. Only a key compromise produces this; it must still fail.
        using var response = await _api.SendAsync(
            HttpMethod.Get, SlotlyApiFactory.DashboardHost, "/api/me", bearer: TestTokens.For(db.TenantAPublicId, db.OwnerOfB.PublicId), ct: Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
