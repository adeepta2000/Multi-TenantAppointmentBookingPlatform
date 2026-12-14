using System.Net;
using System.Net.Http.Json;
using Slotly.Api.Endpoints;
using Slotly.Api.Security;
using Slotly.Api.Tenancy;
using Slotly.IntegrationTests.Support;
using Slotly.Shared.Ids;
using static Slotly.IntegrationTests.Support.SqlServerDatabaseFixture;

namespace Slotly.IntegrationTests.TenantResolution;

/// <summary>
/// Tenant resolution (spec §2.2): custom domain → subdomain → X-Api-Key → JWT claim → none, over the
/// real pipeline. The anonymous booking-page endpoint reports which tenant the request resolved to.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class TenantResolutionTests(SqlServerDatabaseFixture db, SlotlyApiFixture fixture) : IClassFixture<SlotlyApiFixture>
{
    private const string BookingPage = "/api/public/booking-page";

    private readonly SlotlyApiFactory _api = fixture.Api;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Step_1_verified_custom_domain_resolves_its_tenant()
    {
        Assert.Equal(db.TenantAPublicId, await ResolvedTenantAt(TenantADomain));
        Assert.Equal(db.TenantBPublicId, await ResolvedTenantAt(TenantBDomain));
    }

    [Fact]
    public async Task Step_1_unverified_custom_domain_does_not_resolve()
    {
        using var response = await _api.SendAsync(HttpMethod.Get, TenantBUnverifiedDomain, BookingPage, ct: Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Step_2_subdomain_resolves_its_tenant_and_host_case_and_port_do_not_matter()
    {
        Assert.Equal(db.TenantAPublicId, await ResolvedTenantAt(SlotlyApiFactory.SubdomainOf(TenantASlug)));
        Assert.Equal(db.TenantBPublicId, await ResolvedTenantAt("LONDON-PHYSIO.Slotly.App:8443"));
    }

    [Theory]
    [InlineData("no-such-tenant.slotly.app")]   // unknown slug
    [InlineData("www.slotly.app")]              // reserved word: no tenant can own it
    [InlineData("a.b.slotly.app")]              // nested subdomain
    [InlineData("unknown-business.example")]    // unknown custom domain
    [InlineData("127.0.0.1")]                   // IP address
    public async Task Unknown_hosts_resolve_no_tenant_and_tenant_routes_return_404(string host)
    {
        using var response = await _api.SendAsync(HttpMethod.Get, host, BookingPage, ct: Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Step_3_api_key_resolves_its_tenant_on_a_platform_host()
    {
        using var response = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.ApiHost, BookingPage, apiKey: db.ApiKeyOfB, ct: Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(db.TenantBPublicId, (await response.Content.ReadFromJsonAsync<BookingPageResponse>(Ct))!.Id);
    }

    [Fact]
    public async Task Step_3_api_key_matching_the_host_tenant_is_accepted()
    {
        using var response = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.SubdomainOf(TenantASlug), BookingPage, apiKey: db.ApiKeyOfA, ct: Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("revoked")]
    [InlineData("unknown")]
    [InlineData("tampered")]
    [InlineData("malformed")]
    public async Task Step_3_invalid_api_keys_return_401_and_are_logged(string kind)
    {
        var presented = kind switch
        {
            "revoked" => db.RevokedApiKeyOfA,
            "unknown" => "slk_zzzzzzzz_" + new string('a', 40),
            "tampered" => db.ApiKeyOfA[..^1] + (db.ApiKeyOfA[^1] == 'a' ? 'b' : 'a'),
            _ => "not-a-slotly-key",
        };

        using var response = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.ApiHost, BookingPage, apiKey: presented, ct: Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(_api.Logs.Entries, e => e.Category == SecurityEvents.Category && e.EventId.Id == SecurityEvents.InvalidApiKeyId);
    }

    [Fact]
    public async Task Step_4_dashboard_host_takes_the_tenant_from_the_validated_JWT_claim()
    {
        using var response = await _api.SendAsync(
            HttpMethod.Get, SlotlyApiFactory.DashboardHost, BookingPage, bearer: TestTokens.For(db.TenantBPublicId, "user-of-b"), ct: Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(db.TenantBPublicId, (await response.Content.ReadFromJsonAsync<BookingPageResponse>(Ct))!.Id);
    }

    [Fact]
    public async Task Step_4_token_naming_no_tenant_or_an_unknown_tenant_returns_401()
    {
        using var noClaim = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.DashboardHost, "/api/probe-customers", bearer: TestTokens.WithoutTenantClaim(), ct: Ct);
        using var unknown = await _api.SendAsync(
            HttpMethod.Get, SlotlyApiFactory.DashboardHost, "/api/probe-customers", bearer: TestTokens.For(PublicIds.NewUlid(DateTimeOffset.UtcNow)), ct: Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, noClaim.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Contains(_api.Logs.Entries, e => e.EventId.Id == SecurityEvents.TokenTenantUnknownId);
    }

    [Fact]
    public async Task Step_5_no_tenant_returns_404_for_tenant_routes_while_platform_routes_continue()
    {
        using var tenantRoute = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.DashboardHost, BookingPage, ct: Ct);
        using var tenantRouteAuthenticatedOnly = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.DashboardHost, "/api/probe-customers", ct: Ct);
        using var platformRoute = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.DashboardHost, "/health", ct: Ct);

        Assert.Equal(HttpStatusCode.NotFound, tenantRoute.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, tenantRouteAuthenticatedOnly.StatusCode);
        Assert.Equal(HttpStatusCode.OK, platformRoute.StatusCode);
    }

    [Fact]
    public async Task A_host_that_names_an_unknown_tenant_is_authoritative_a_valid_token_cannot_substitute_its_own_tenant()
    {
        using var response = await _api.SendAsync(
            HttpMethod.Get, "no-such-tenant.slotly.app", "/api/probe-customers", bearer: TestTokens.For(db.TenantAPublicId), ct: Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Tenant_route_on_a_resolved_host_without_credentials_is_401_not_data()
    {
        using var response = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.SubdomainOf(TenantASlug), "/api/probe-customers", ct: Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Warm_resolution_costs_no_database_round_trip()
    {
        // A fresh host, so its cache starts cold and the count is exact.
        await using var api = new SlotlyApiFactory(db);
        var subdomain = SlotlyApiFactory.SubdomainOf(TenantASlug);
        var token = TestTokens.For(db.TenantAPublicId);
        ApiKey_PrefixOf(db.ApiKeyOfB, out var keyPrefix);

        for (var i = 0; i < 25; i++)
        {
            using var bySubdomain = await api.SendAsync(HttpMethod.Get, subdomain, BookingPage, ct: Ct);
            using var byDomain = await api.SendAsync(HttpMethod.Get, TenantBDomain, BookingPage, ct: Ct);
            using var byKey = await api.SendAsync(HttpMethod.Get, SlotlyApiFactory.ApiHost, BookingPage, apiKey: db.ApiKeyOfB, ct: Ct);
            using var byClaim = await api.SendAsync(HttpMethod.Get, SlotlyApiFactory.DashboardHost, BookingPage, bearer: token, ct: Ct);
            using var unknown = await api.SendAsync(HttpMethod.Get, "no-such-tenant.slotly.app", BookingPage, ct: Ct);

            Assert.Equal(HttpStatusCode.OK, bySubdomain.StatusCode);
            Assert.Equal(HttpStatusCode.OK, byDomain.StatusCode);
            Assert.Equal(HttpStatusCode.OK, byKey.StatusCode);
            Assert.Equal(HttpStatusCode.OK, byClaim.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        }

        // 125 requests, five distinct lookups: exactly one database query each.
        var store = api.ResolutionStore;
        Assert.Equal(1, store.CountFor("slug:" + TenantASlug));
        Assert.Equal(1, store.CountFor("domain:" + TenantBDomain));
        Assert.Equal(1, store.CountFor("apikey:" + keyPrefix));
        Assert.Equal(1, store.CountFor("public-id:" + db.TenantAPublicId));
        Assert.Equal(1, store.CountFor("slug:no-such-tenant")); // misses are cached too
        Assert.Equal(5, store.Calls.Count);
    }

    [Fact]
    public async Task Concurrent_cold_requests_for_one_host_collapse_into_one_database_query()
    {
        await using var api = new SlotlyApiFactory(db);
        var subdomain = SlotlyApiFactory.SubdomainOf(TenantBSlug);

        var responses = await Task.WhenAll(Enumerable.Range(0, 40)
            .Select(_ => api.SendAsync(HttpMethod.Get, subdomain, BookingPage, ct: Ct)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, api.ResolutionStore.CountFor("slug:" + TenantBSlug));
        foreach (var r in responses)
        {
            r.Dispose();
        }
    }

    [Theory]
    [InlineData("nadia-salon.slotly.app", HostKind.Subdomain, "nadia-salon")]
    [InlineData("NADIA-SALON.SLOTLY.APP.", HostKind.Subdomain, "nadia-salon")]
    [InlineData("booking.nadiasalon.com", HostKind.CustomDomain, null)]
    [InlineData("app.slotly.io", HostKind.Platform, null)]
    [InlineData("localhost", HostKind.Platform, null)]
    [InlineData("slotly.app", HostKind.Platform, null)]
    [InlineData("www.slotly.app", HostKind.Unresolvable, null)]
    [InlineData("api.slotly.app", HostKind.Unresolvable, null)]
    [InlineData("x--y.slotly.app", HostKind.Unresolvable, null)]
    [InlineData("a.b.slotly.app", HostKind.Unresolvable, null)]
    [InlineData("10.0.0.1", HostKind.Unresolvable, null)]
    [InlineData("", HostKind.Unresolvable, null)]
    public void Host_classifier(string host, HostKind kind, string? slug)
    {
        var classification = new TenantHostClassifier(new TenantHostOptions()).Classify(host);

        Assert.Equal(kind, classification.Kind);
        Assert.Equal(slug, classification.Slug);
    }

    private async Task<string?> ResolvedTenantAt(string host)
    {
        using var response = await _api.SendAsync(HttpMethod.Get, host, BookingPage, ct: Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<BookingPageResponse>(Ct))!.Id;
    }

    private static void ApiKey_PrefixOf(string key, out string prefix) =>
        Assert.True(Slotly.Domain.Tenancy.ApiKey.TryGetPrefix(key, out prefix));
}
