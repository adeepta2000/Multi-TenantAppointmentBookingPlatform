using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Slotly.IntegrationTests.Support;
using static Slotly.IntegrationTests.Support.SqlServerDatabaseFixture;

namespace Slotly.IntegrationTests.RateLimiting;

/// <summary>
/// Part B: the rate limiter is partitioned by RESOLVED tenant, so one tenant hammering an endpoint
/// exhausts only its own budget and never degrades another tenant's.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class TenantRateLimitingTests(SqlServerDatabaseFixture db)
{
    private const int TenantLimit = 5;
    private const string BookingPage = "/api/public/booking-page";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SlotlyApiFactory LowLimitApi() => new(db, new Dictionary<string, string?>
    {
        ["RateLimiting:Tenant:PermitLimit"] = TenantLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["RateLimiting:Tenant:WindowSeconds"] = "300",
    });

    [Fact]
    public async Task Tenant_A_exhausting_its_limit_gets_429_naming_the_limit_while_tenant_B_is_unaffected()
    {
        await using var api = LowLimitApi();
        var aHost = SlotlyApiFactory.SubdomainOf(TenantASlug);
        var bHost = SlotlyApiFactory.SubdomainOf(TenantBSlug);

        for (var i = 0; i < TenantLimit; i++)
        {
            using var ok = await api.SendAsync(HttpMethod.Get, aHost, BookingPage, ct: Ct);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        using var limited = await api.SendAsync(HttpMethod.Get, aHost, BookingPage, ct: Ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        var problem = await limited.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        Assert.Contains($"{TenantLimit} requests per 300 seconds", problem!.Detail, StringComparison.Ordinal);
        Assert.Contains("higher plan", problem.Detail, StringComparison.Ordinal);

        // B still has its whole budget.
        for (var i = 0; i < TenantLimit; i++)
        {
            using var b = await api.SendAsync(HttpMethod.Get, bHost, BookingPage, ct: Ct);
            Assert.Equal(HttpStatusCode.OK, b.StatusCode);
        }
    }

    [Fact]
    public async Task One_tenant_hammering_in_parallel_does_not_degrade_another()
    {
        await using var api = LowLimitApi();
        var aHost = SlotlyApiFactory.SubdomainOf(TenantASlug);
        var bHost = SlotlyApiFactory.SubdomainOf(TenantBSlug);

        var hammer = Enumerable.Range(0, 60).Select(_ => api.SendAsync(HttpMethod.Get, aHost, BookingPage, ct: Ct)).ToList();
        var bystander = Enumerable.Range(0, TenantLimit).Select(_ => api.SendAsync(HttpMethod.Get, bHost, BookingPage, ct: Ct)).ToList();

        var aResults = await Task.WhenAll(hammer);
        var bResults = await Task.WhenAll(bystander);

        Assert.Equal(TenantLimit, aResults.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(60 - TenantLimit, aResults.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
        Assert.All(bResults, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        foreach (var r in aResults.Concat(bResults))
        {
            r.Dispose();
        }
    }

    [Fact]
    public async Task The_partition_is_the_tenant_not_the_channel()
    {
        // A's budget is shared by its booking page, its dashboard (JWT) and its API keys.
        await using var api = LowLimitApi();

        for (var i = 0; i < TenantLimit; i++)
        {
            using var viaSubdomain = await api.SendAsync(HttpMethod.Get, SlotlyApiFactory.SubdomainOf(TenantASlug), BookingPage, ct: Ct);
            Assert.Equal(HttpStatusCode.OK, viaSubdomain.StatusCode);
        }

        using var viaDashboard = await api.SendAsync(
            HttpMethod.Get, SlotlyApiFactory.DashboardHost, BookingPage, bearer: TestTokens.For(db.TenantAPublicId), ct: Ct);
        using var viaApiKey = await api.SendAsync(HttpMethod.Get, SlotlyApiFactory.ApiHost, BookingPage, apiKey: db.ApiKeyOfA, ct: Ct);
        using var bViaApiKey = await api.SendAsync(HttpMethod.Get, SlotlyApiFactory.ApiHost, BookingPage, apiKey: db.ApiKeyOfB, ct: Ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, viaDashboard.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, viaApiKey.StatusCode);
        Assert.Equal(HttpStatusCode.OK, bViaApiKey.StatusCode);
    }
}
