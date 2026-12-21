using System.Net;
using Slotly.Api.Security;
using Slotly.IntegrationTests.Support;
using static Slotly.IntegrationTests.Support.SqlServerDatabaseFixture;

namespace Slotly.IntegrationTests.Identity;

/// <summary>
/// Tenant users and platform staff are two identity systems with two token audiences, two token types
/// and two signing keys (spec §3.2, TenantUsers and PlatformUsers). A tenant token must NEVER authenticate a
/// platform endpoint, and a platform token must NEVER authenticate a tenant endpoint. Both directions,
/// with genuine tokens and with forgeries that mix the two.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class TokenAudienceSeparationTests(SqlServerDatabaseFixture db, SlotlyApiFixture fixture) : IClassFixture<SlotlyApiFixture>
{
    private const string PlatformMe = "/api/platform/me";
    private const string TenantMe = "/api/me";

    private readonly SlotlyApiFactory _api = fixture.Api;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ------------------------------------------------------------------------------------------
    // Controls: each token works where it belongs.
    // ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Control_each_token_works_on_its_own_side()
    {
        var tenant = await _api.LoginAsync(TenantASlug, db.OwnerOfA.Email, db.OwnerOfA.Password, Ct);
        var platform = await _api.PlatformLoginAsync(db.SuperAdmin, Ct);

        using var tenantOk = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.DashboardHost, TenantMe, bearer: tenant.AccessToken, ct: Ct);
        using var platformOk = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.DashboardHost, PlatformMe, bearer: platform, ct: Ct);

        Assert.Equal(HttpStatusCode.OK, tenantOk.StatusCode);
        Assert.Equal(HttpStatusCode.OK, platformOk.StatusCode);

        var jwt = AuthClient.Read(platform);
        Assert.Equal(SlotlyTokenTypes.Platform, jwt.Typ);
        Assert.Contains(SlotlyApiFactory.PlatformAudience, jwt.Audiences);
        Assert.False(jwt.TryGetClaim(SlotlyClaims.TenantPublicId, out _));
    }

    // ------------------------------------------------------------------------------------------
    // Direction 1: tenant token -> platform endpoint.
    // ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(SlotlyApiFactory.DashboardHost)]
    [InlineData(SlotlyApiFactory.ApiHost)]
    public async Task A_genuine_tenant_token_never_authenticates_a_platform_endpoint(string host)
    {
        var tenant = await _api.LoginAsync(TenantASlug, db.OwnerOfA.Email, db.OwnerOfA.Password, Ct);

        using var me = await _api.SendAsync(HttpMethod.Get, host, PlatformMe, bearer: tenant.AccessToken, ct: Ct);
        using var impersonate = await _api.SendAsync(
            HttpMethod.Post, host, $"/api/platform/tenants/{db.TenantBPublicId}/impersonations", bearer: tenant.AccessToken,
            json: new { reason = "Tenant user trying to reach the platform", userId = (string?)null }, ct: Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, impersonate.StatusCode);
        Assert.Contains(_api.Logs.Entries, e => e.Category == SecurityEvents.Category && e.EventId.Id == SecurityEvents.WrongAudienceForRouteId);
    }

    [Fact]
    public async Task A_tenant_owners_token_is_not_promoted_by_any_role_it_holds()
    {
        // The owner holds every tenant permission. None of it is a platform permission.
        var owner = await _api.LoginAsync(TenantASlug, db.OwnerOfA.Email, db.OwnerOfA.Password, Ct);
        using var response = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.DashboardHost, PlatformMe, bearer: owner.AccessToken, ct: Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Forgery_tenant_token_readdressed_to_the_platform_audience_is_refused()
    {
        var forged = TestTokens.TenantTokenForPlatformAudience(db.TenantAPublicId, db.OwnerOfA.PublicId);

        using var platform = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.DashboardHost, PlatformMe, bearer: forged, ct: Ct);
        using var tenant = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.DashboardHost, TenantMe, bearer: forged, ct: Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, platform.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, tenant.StatusCode);
    }

    [Fact]
    public async Task Forgery_platform_shaped_token_signed_with_the_tenant_key_is_refused()
    {
        // An attacker who somehow obtained the TENANT signing key still cannot mint platform tokens.
        var forged = TestTokens.PlatformShaped(db.SuperAdmin.PublicId, SlotlyApiFactory.SigningKey);

        using var response = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.DashboardHost, PlatformMe, bearer: forged, ct: Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ------------------------------------------------------------------------------------------
    // Direction 2: platform token -> tenant endpoint.
    // ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(SlotlyApiFactory.DashboardHost, TenantMe)]
    [InlineData(SlotlyApiFactory.DashboardHost, "/api/users")]
    [InlineData(SlotlyApiFactory.DashboardHost, "/api/probe-customers")]
    [InlineData("nadia-salon.slotly.app", TenantMe)]
    [InlineData("nadia-salon.slotly.app", "/api/probe-customers")]
    [InlineData("nadia-salon.slotly.app", "/api/public/booking-page")]
    public async Task A_genuine_platform_token_never_authenticates_a_tenant_endpoint(string host, string path)
    {
        var platform = await _api.PlatformLoginAsync(db.SuperAdmin, Ct);

        using var response = await _api.SendAsync(HttpMethod.Get, host, path, bearer: platform, ct: Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Forgery_tenant_claims_signed_with_the_platform_key_are_refused_on_tenant_routes()
    {
        var forged = TestTokens.TenantClaimsSignedWithPlatformKey(db.TenantAPublicId, db.OwnerOfA.PublicId);

        using var response = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.DashboardHost, TenantMe, bearer: forged, ct: Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Platform_routes_do_not_exist_on_a_tenant_host()
    {
        var platform = await _api.PlatformLoginAsync(db.SuperAdmin, Ct);

        using var response = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.SubdomainOf(TenantASlug), PlatformMe, bearer: platform, ct: Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_tenant_user_cannot_sign_in_to_the_platform_with_tenant_credentials()
    {
        using var response = await _api.SendAsync(
            HttpMethod.Post, SlotlyApiFactory.DashboardHost, "/api/platform/auth/login",
            json: new Slotly.Api.Identity.LoginRequest(db.OwnerOfA.Email, db.OwnerOfA.Password), ct: Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
