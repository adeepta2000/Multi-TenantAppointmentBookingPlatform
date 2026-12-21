using System.Net;
using System.Text.Json;
using Slotly.Api.Identity;
using Slotly.Domain.Identity;
using Slotly.IntegrationTests.Support;
using static Slotly.IntegrationTests.Support.SqlServerDatabaseFixture;

namespace Slotly.IntegrationTests.Observability;

/// <summary>Correlation ids, ProblemDetails, health checks and the OpenAPI document.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class ObservabilityTests(SqlServerDatabaseFixture db, SlotlyApiFixture fixture) : IClassFixture<SlotlyApiFixture>
{
    private readonly SlotlyApiFactory _api = fixture.Api;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/health")]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_endpoints_report_healthy(string path)
    {
        using var response = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.ApiHost, path, ct: Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task The_OpenAPI_document_describes_both_token_schemes_and_the_auth_routes()
    {
        using var json = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.ApiHost, "/swagger/v1/swagger.json", ct: Ct);
        Assert.Equal(HttpStatusCode.OK, json.StatusCode);

        var body = await json.Content.ReadAsStringAsync(Ct);
        Assert.Contains("/api/auth/tenants/{tenant}/login", body, StringComparison.Ordinal);
        Assert.Contains("/api/platform/tenants/{tenantId}/impersonations", body, StringComparison.Ordinal);
        Assert.Contains("TenantBearer", body, StringComparison.Ordinal);
        Assert.Contains("PlatformBearer", body, StringComparison.Ordinal);

        using var ui = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.ApiHost, "/swagger/index.html", ct: Ct);
        Assert.Equal(HttpStatusCode.OK, ui.StatusCode);
    }

    [Fact]
    public async Task A_caller_supplied_correlation_id_is_echoed_and_one_is_generated_otherwise()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://{SlotlyApiFactory.ApiHost}/health/live");
        request.Headers.Add("X-Correlation-Id", "test-correlation-123");
        using var client = _api.CreateClient();
        using var echoed = await client.SendAsync(request, Ct);
        Assert.Equal("test-correlation-123", Assert.Single(echoed.Headers.GetValues("X-Correlation-Id")));

        using var generated = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.ApiHost, "/health/live", ct: Ct);
        Assert.False(string.IsNullOrWhiteSpace(Assert.Single(generated.Headers.GetValues("X-Correlation-Id"))));
    }

    [Fact]
    public async Task Errors_are_ProblemDetails_carrying_code_trace_and_correlation_ids()
    {
        var owner = await _api.LoginAsync(TenantASlug, db.OwnerOfA.Email, db.OwnerOfA.Password, Ct);

        // A domain rule violation (reserved role name) surfaces as a 400 naming the rule, not a 500.
        using var response = await _api.SendAsync(HttpMethod.Post, SlotlyApiFactory.DashboardHost, "/api/roles", bearer: owner.AccessToken,
            json: new CreateRoleRequest("Admin", null, [Permissions.CalendarViewAll]), ct: Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("role.name_reserved", doc.RootElement.GetProperty("code").GetString());
        Assert.False(string.IsNullOrEmpty(doc.RootElement.GetProperty("traceId").GetString()));
        Assert.Equal(
            Assert.Single(response.Headers.GetValues("X-Correlation-Id")),
            doc.RootElement.GetProperty("correlationId").GetString());
    }

    [Fact]
    public async Task An_unknown_route_is_a_ProblemDetails_404()
    {
        using var response = await _api.SendAsync(HttpMethod.Get, SlotlyApiFactory.ApiHost, "/api/does-not-exist", ct: Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
