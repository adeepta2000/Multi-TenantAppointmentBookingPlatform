using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Slotly.Api.Endpoints;
using Slotly.Api.Security;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Infrastructure.Persistence;
using Slotly.IntegrationTests.Support;
using Slotly.Shared.Ids;
using static Slotly.IntegrationTests.Support.SqlServerDatabaseFixture;

namespace Slotly.IntegrationTests.TenantIsolation;

/// <summary>
/// THE ISOLATION SUITE (BR-01, spec §1.6 and §2.2, layer 4). Tenant A and Tenant B are seeded with
/// overlapping-looking data (a customer with the same name and phone at both). Authenticated as A,
/// every test actively tries to reach B, over the real HTTP pipeline. These are the tests that let us
/// claim the product is safe; every new tenant-scoped endpoint adds its cases here.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class CrossTenantIsolationSuite(SqlServerDatabaseFixture db, SlotlyApiFixture fixture) : IClassFixture<SlotlyApiFixture>
{
    private const string Customers = "/api/probe-customers";

    private readonly SlotlyApiFactory _api = fixture.Api;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The three ways a request is "authenticated as A".</summary>
    public enum AsA
    {
        DashboardJwt,       // app.slotly.io, tenant from the JWT claim
        OwnSubdomainJwt,    // nadia-salon.slotly.app, tenant from the host, JWT must match
        ApiKey,             // api.slotly.io, tenant from X-Api-Key
    }

    // ------------------------------------------------------------------------------------------
    // 1. GET a Tenant B record by its id, authenticated as A -> 404. Exactly 404: NOT 403.
    // ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(AsA.DashboardJwt)]
    [InlineData(AsA.OwnSubdomainJwt)]
    [InlineData(AsA.ApiKey)]
    public async Task Isolation_1_GET_tenant_B_record_by_id_as_A_returns_404_not_403(AsA channel)
    {
        using var response = await SendAsA(channel, HttpMethod.Get, $"{Customers}/{db.LookAlikeOfBPublicId}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain(db.LookAlikeOfBPublicId, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(AsA.DashboardJwt)]
    [InlineData(AsA.ApiKey)]
    public async Task Isolation_1_B_record_is_indistinguishable_from_a_record_that_does_not_exist(AsA channel)
    {
        using var crossTenant = await SendAsA(channel, HttpMethod.Get, $"{Customers}/{db.LookAlikeOfBPublicId}");
        using var nonexistent = await SendAsA(channel, HttpMethod.Get, $"{Customers}/{PublicIds.NewUlid(DateTimeOffset.UtcNow)}");

        var a = await crossTenant.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        var b = await nonexistent.Content.ReadFromJsonAsync<ProblemDetails>(Ct);

        Assert.Equal(nonexistent.StatusCode, crossTenant.StatusCode);
        Assert.Equal((b!.Status, b.Title, b.Detail, b.Type), (a!.Status, a.Title, a.Detail, a.Type));
        Assert.Equal(nonexistent.Content.Headers.ContentType, crossTenant.Content.Headers.ContentType);
    }

    [Theory]
    [InlineData(AsA.DashboardJwt)]
    [InlineData(AsA.OwnSubdomainJwt)]
    [InlineData(AsA.ApiKey)]
    public async Task Isolation_1_control_A_can_read_its_own_look_alike_record(AsA channel)
    {
        // Without this, the 404s above could be passing because nothing works at all.
        using var response = await SendAsA(channel, HttpMethod.Get, $"{Customers}/{db.LookAlikeOfAPublicId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var customer = await response.Content.ReadFromJsonAsync<ProbeCustomerResponse>(Ct);
        Assert.Equal(new ProbeCustomerResponse(db.LookAlikeOfAPublicId, LookAlikeName, LookAlikePhone), customer);
    }

    // ------------------------------------------------------------------------------------------
    // 2. List endpoints, authenticated as A, return only A's rows, never B's.
    // ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(AsA.DashboardJwt)]
    [InlineData(AsA.OwnSubdomainJwt)]
    [InlineData(AsA.ApiKey)]
    public async Task Isolation_2_list_as_A_returns_exactly_A_rows_and_none_of_B(AsA channel)
    {
        using var response = await SendAsA(channel, HttpMethod.Get, Customers);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var listed = (await response.Content.ReadFromJsonAsync<List<ProbeCustomerResponse>>(Ct))!.Select(c => c.Id).ToHashSet();

        var ofA = await PublicIdsOf(db.TenantA);
        var ofB = await PublicIdsOf(db.TenantB);

        Assert.NotEmpty(ofB);
        Assert.Contains(db.LookAlikeOfAPublicId, listed);
        Assert.Empty(listed.Intersect(ofB));
        Assert.True(listed.SetEquals(ofA), "The list must be exactly A's rows.");
    }

    // ------------------------------------------------------------------------------------------
    // 3. PUT / DELETE against a B record, authenticated as A -> 404, and B's row is untouched.
    // ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(AsA.DashboardJwt)]
    [InlineData(AsA.OwnSubdomainJwt)]
    [InlineData(AsA.ApiKey)]
    public async Task Isolation_3_PUT_tenant_B_record_as_A_returns_404_and_changes_nothing(AsA channel)
    {
        using var response = await SendAsA(channel, HttpMethod.Put, $"{Customers}/{db.LookAlikeOfBPublicId}", new { name = "Renamed by A" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertLookAlikeOfBUntouched();
    }

    [Theory]
    [InlineData(AsA.DashboardJwt)]
    [InlineData(AsA.OwnSubdomainJwt)]
    [InlineData(AsA.ApiKey)]
    public async Task Isolation_3_DELETE_tenant_B_record_as_A_returns_404_and_deletes_nothing(AsA channel)
    {
        using var response = await SendAsA(channel, HttpMethod.Delete, $"{Customers}/{db.LookAlikeOfBPublicId}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertLookAlikeOfBUntouched();
    }

    [Fact]
    public async Task Isolation_3_control_A_can_PUT_and_DELETE_its_own_record()
    {
        string ownId;
        await using (var asA = db.CreateContext(db.TenantA))
        {
            var own = Slotly.Domain.Throwaway.ProbeCustomer.Create("Disposable (A)", "+15550000001", DateTimeOffset.UtcNow);
            asA.ProbeCustomers.Add(own);
            await asA.SaveChangesAsync(Ct);
            ownId = own.PublicId;
        }

        using var put = await SendAsA(AsA.DashboardJwt, HttpMethod.Put, $"{Customers}/{ownId}", new { name = "Renamed (A)" });
        using var delete = await SendAsA(AsA.DashboardJwt, HttpMethod.Delete, $"{Customers}/{ownId}");

        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
    }

    // ------------------------------------------------------------------------------------------
    // 4. A forged JWT carrying B's tenant claim, presented by an A user -> 401.
    // ------------------------------------------------------------------------------------------

    public enum Forgery
    {
        TamperedClaimOnGenuineToken,
        SignedWithAttackerKey,
        UnsignedAlgNone,
    }

    [Theory]
    [InlineData(Forgery.TamperedClaimOnGenuineToken)]
    [InlineData(Forgery.SignedWithAttackerKey)]
    [InlineData(Forgery.UnsignedAlgNone)]
    public async Task Isolation_4_forged_JWT_with_B_tenant_claim_returns_401(Forgery forgery)
    {
        var forged = forgery switch
        {
            Forgery.TamperedClaimOnGenuineToken => TestTokens.TamperedTenantClaim(TestTokens.For(db.TenantAPublicId), db.TenantBPublicId),
            Forgery.SignedWithAttackerKey => TestTokens.SignedWithAttackerKey(db.TenantBPublicId),
            Forgery.UnsignedAlgNone => TestTokens.Unsigned(db.TenantBPublicId),
            _ => throw new ArgumentOutOfRangeException(nameof(forgery)),
        };

        foreach (var (host, path) in new[]
                 {
                     (SlotlyApiFactory.DashboardHost, $"{Customers}/{db.LookAlikeOfBPublicId}"),
                     (SlotlyApiFactory.DashboardHost, Customers),
                     (SlotlyApiFactory.SubdomainOf(TenantBSlug), Customers),
                     (SlotlyApiFactory.SubdomainOf(TenantBSlug), "/api/public/booking-page"), // even an anonymous route
                 })
        {
            using var response = await _api.SendAsync(HttpMethod.Get, host, path, bearer: forged, ct: Ct);

            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{forgery} at {host}{path}: expected 401, got {(int)response.StatusCode}.");
            Assert.DoesNotContain(LookAlikeName, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        Assert.Contains(_api.Logs.Entries, e => e.Category == SecurityEvents.Category && e.EventId.Id == SecurityEvents.BearerTokenRejectedId);
    }

    // ------------------------------------------------------------------------------------------
    // 5. A request to B's subdomain carrying an A token -> 401, logged as a security event.
    //    (The critical host/claim match check from Part A.)
    // ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(TenantBSlug + ".slotly.app", Customers)]
    [InlineData(TenantBSlug + ".slotly.app", "/api/public/booking-page")]
    [InlineData(TenantBDomain, Customers)]
    public async Task Isolation_5_A_token_sent_to_B_host_returns_401_and_logs_a_security_event(string bHost, string path)
    {
        var tokenOfA = TestTokens.For(db.TenantAPublicId);

        using var response = await _api.SendAsync(HttpMethod.Get, bHost, path, bearer: tokenOfA, ct: Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(LookAlikeName, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        AssertMismatchLogged("JWT", credentialTenant: db.TenantAPublicId, resolvedTenant: db.TenantBPublicId, bHost);
    }

    [Fact]
    public async Task Isolation_5_A_api_key_sent_to_B_subdomain_returns_401_and_logs_a_security_event()
    {
        var bHost = SlotlyApiFactory.SubdomainOf(TenantBSlug);

        using var response = await _api.SendAsync(HttpMethod.Get, bHost, Customers, apiKey: db.ApiKeyOfA, ct: Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AssertMismatchLogged("API key", credentialTenant: db.TenantAPublicId, resolvedTenant: db.TenantBPublicId, bHost);
    }

    [Fact]
    public async Task Isolation_5_A_api_key_with_B_token_returns_401()
    {
        // Two credentials for two tenants on a platform host: neither may win.
        using var response = await _api.SendAsync(
            HttpMethod.Get, SlotlyApiFactory.ApiHost, Customers, bearer: TestTokens.For(db.TenantBPublicId), apiKey: db.ApiKeyOfA, ct: Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AssertMismatchLogged("JWT", credentialTenant: db.TenantBPublicId, resolvedTenant: db.TenantAPublicId, SlotlyApiFactory.ApiHost);
    }

    [Fact]
    public async Task Isolation_5_control_A_token_on_A_subdomain_is_accepted()
    {
        using var response = await _api.SendAsync(
            HttpMethod.Get, SlotlyApiFactory.SubdomainOf(TenantASlug), Customers, bearer: TestTokens.For(db.TenantAPublicId), ct: Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ------------------------------------------------------------------------------------------
    // 6. An entity loaded under A's context and saved under B's context -> the interceptor throws.
    //    Uses the API's own DI container, so the production DbContext wiring is what is under test.
    // ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Isolation_6_entity_loaded_under_A_and_updated_under_B_is_rejected_by_the_interceptor()
    {
        var loadedUnderA = await LoadLookAlikeOfAInScope();

        await using var scopeB = ScopeFor(db.TenantB, out var dbB);
        dbB.ProbeCustomers.Attach(loadedUnderA);
        loadedUnderA.Rename("Saved under B");

        await Assert.ThrowsAsync<TenantIsolationViolationException>(() => dbB.SaveChangesAsync(Ct));
        await AssertLookAlikeOfAUntouched();
    }

    [Fact]
    public async Task Isolation_6_entity_loaded_under_A_and_deleted_under_B_is_rejected_by_the_interceptor()
    {
        var loadedUnderA = await LoadLookAlikeOfAInScope();

        await using var scopeB = ScopeFor(db.TenantB, out var dbB);
        dbB.ProbeCustomers.Remove(loadedUnderA);

        await Assert.ThrowsAsync<TenantIsolationViolationException>(() => dbB.SaveChangesAsync(Ct));
        await AssertLookAlikeOfAUntouched();
    }

    [Fact]
    public async Task Isolation_6_entity_loaded_under_A_and_reinserted_under_B_is_rejected_by_the_interceptor()
    {
        // Copying A's entity into B as a "new" row with A's TenantId still on it.
        var loadedUnderA = await LoadLookAlikeOfAInScope();
        var copy = Slotly.Domain.Throwaway.ProbeCustomer.Create(loadedUnderA.Name, "+15550000002", DateTimeOffset.UtcNow);
        copy.TenantId = loadedUnderA.TenantId;

        await using var scopeB = ScopeFor(db.TenantB, out var dbB);
        dbB.ProbeCustomers.Add(copy);

        await Assert.ThrowsAsync<TenantIsolationViolationException>(() => dbB.SaveChangesAsync(Ct));
    }

    // ------------------------------------------------------------------------------------------
    // 7. A raw query bypasses the filter, so the architecture test must catch it.
    //    This half proves the bypass is real (the guard is not theoretical); the other half,
    //    Slotly.ArchitectureTests/TenantIsolation/RawSqlUsageTests, proves the guard fires on this
    //    exact code and that production code contains none of it.
    // ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Isolation_7_raw_SQL_bypasses_the_query_filter_which_is_why_the_architecture_test_bans_it()
    {
        await using var asA = db.CreateContext(db.TenantA);

        var viaLinq = await asA.ProbeCustomers.Select(c => c.TenantId).Distinct().ToListAsync(Ct);
        var viaRawSql = await asA.Database
            .SqlQuery<long>($"SELECT DISTINCT TenantId AS [Value] FROM ProbeCustomers")
            .ToListAsync(Ct);

        Assert.Equal([db.TenantA], viaLinq);
        Assert.Contains(db.TenantB, viaRawSql); // the leak the architecture test exists to prevent
    }

    // ------------------------------------------------------------------------------------------

    private Task<HttpResponseMessage> SendAsA(AsA channel, HttpMethod method, string path, object? json = null) => channel switch
    {
        AsA.DashboardJwt => _api.SendAsync(method, SlotlyApiFactory.DashboardHost, path, bearer: TestTokens.For(db.TenantAPublicId), json: json, ct: Ct),
        AsA.OwnSubdomainJwt => _api.SendAsync(method, SlotlyApiFactory.SubdomainOf(TenantASlug), path, bearer: TestTokens.For(db.TenantAPublicId), json: json, ct: Ct),
        AsA.ApiKey => _api.SendAsync(method, SlotlyApiFactory.ApiHost, path, apiKey: db.ApiKeyOfA, json: json, ct: Ct),
        _ => throw new ArgumentOutOfRangeException(nameof(channel)),
    };

    private async Task<HashSet<string>> PublicIdsOf(long tenantId)
    {
        await using var context = db.CreateContext(tenantId);
        return (await context.ProbeCustomers.Select(c => c.PublicId).ToListAsync(Ct)).ToHashSet();
    }

    private async Task AssertLookAlikeOfBUntouched()
    {
        await using var asB = db.CreateContext(db.TenantB);
        var row = await asB.ProbeCustomers.AsNoTracking().SingleAsync(c => c.PublicId == db.LookAlikeOfBPublicId, Ct);
        Assert.Equal(LookAlikeName, row.Name);
        Assert.Equal(db.TenantB, row.TenantId);
    }

    private async Task AssertLookAlikeOfAUntouched()
    {
        await using var asA = db.CreateContext(db.TenantA);
        var row = await asA.ProbeCustomers.AsNoTracking().SingleAsync(c => c.PublicId == db.LookAlikeOfAPublicId, Ct);
        Assert.Equal(LookAlikeName, row.Name);
        Assert.Equal(db.TenantA, row.TenantId);
    }

    private async Task<Slotly.Domain.Throwaway.ProbeCustomer> LoadLookAlikeOfAInScope()
    {
        await using var scopeA = ScopeFor(db.TenantA, out var dbA);
        return await dbA.ProbeCustomers.AsNoTracking().SingleAsync(c => c.PublicId == db.LookAlikeOfAPublicId, Ct);
    }

    private AsyncServiceScope ScopeFor(long tenantId, out SlotlyDbContext context)
    {
        var scope = _api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextSetter>().SetTenant(tenantId);
        context = scope.ServiceProvider.GetRequiredService<SlotlyDbContext>();
        return scope;
    }

    private void AssertMismatchLogged(string credential, string credentialTenant, string resolvedTenant, string host)
    {
        var logged = _api.Logs.Entries.Where(e =>
                e.Category == SecurityEvents.Category
                && e.EventId.Id == SecurityEvents.TenantCredentialMismatchId
                && e.Message.Contains($"{credential} for tenant {credentialTenant}", StringComparison.Ordinal)
                && e.Message.Contains($"presented to tenant {resolvedTenant}", StringComparison.Ordinal)
                && e.Message.Contains(host, StringComparison.Ordinal))
            .ToList();

        Assert.True(logged.Count > 0, "Expected a TenantCredentialMismatch security event. Security log:" + Environment.NewLine +
            string.Join(Environment.NewLine, _api.Logs.Entries.Where(e => e.Category == SecurityEvents.Category).Select(e => e.Message)));
        Assert.All(logged, e => Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Warning, e.Level));
    }
}
