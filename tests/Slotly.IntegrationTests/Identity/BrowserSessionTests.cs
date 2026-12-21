using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Slotly.Api.Identity;
using Slotly.IntegrationTests.Support;
using static Slotly.IntegrationTests.Support.SqlServerDatabaseFixture;

namespace Slotly.IntegrationTests.Identity;

/// <summary>
/// Cookie mode for the dashboard SPA: with <c>X-Slotly-Session: cookie</c> the refresh token travels only
/// in an httpOnly, SameSite=Strict cookie scoped to /api/auth, never in a body script could read. Rotation
/// and reuse detection behave exactly as in body mode.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class BrowserSessionTests(SlotlyApiFixture fixture) : IClassFixture<SlotlyApiFixture>
{
    private readonly SlotlyApiFactory _api = fixture.Api;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Cookie_mode_sign_in_puts_the_refresh_token_in_an_httpOnly_cookie_and_not_in_the_body()
    {
        using var response = await SendAsync("/api/auth/tenants/" + TenantASlug + "/login", new LoginRequest(SharedEmail, SamPasswordAtA), cookieMode: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<TokenResponse>(Ct))!;
        Assert.False(string.IsNullOrEmpty(body.AccessToken));
        Assert.Equal(string.Empty, body.RefreshToken);

        var cookie = SessionCookieHeader(response);
        Assert.NotNull(cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/auth", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Body_mode_is_unchanged_and_sets_no_cookie()
    {
        using var response = await SendAsync("/api/auth/tenants/" + TenantASlug + "/login", new LoginRequest(SharedEmail, SamPasswordAtA), cookieMode: false);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(string.IsNullOrEmpty((await response.Content.ReadFromJsonAsync<TokenResponse>(Ct))!.RefreshToken));
        Assert.Null(SessionCookieHeader(response));
    }

    [Fact]
    public async Task The_cookie_refreshes_rotates_and_a_reused_cookie_is_refused_and_cleared()
    {
        using var login = await SendAsync("/api/auth/tenants/" + TenantASlug + "/login", new LoginRequest(SharedEmail, SamPasswordAtA), cookieMode: true);
        var first = CookieValue(login)!;

        using var refreshed = await SendAsync("/api/auth/refresh", new RefreshRequest(null), cookieMode: true, cookie: first);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        Assert.Equal(string.Empty, (await refreshed.Content.ReadFromJsonAsync<TokenResponse>(Ct))!.RefreshToken);
        var second = CookieValue(refreshed);
        Assert.False(string.IsNullOrEmpty(second));
        Assert.NotEqual(first, second);

        // The spent cookie is a reuse: refused, and the browser is told to drop it.
        using var reused = await SendAsync("/api/auth/refresh", new RefreshRequest(null), cookieMode: true, cookie: first);
        Assert.Equal(HttpStatusCode.Unauthorized, reused.StatusCode);
        Assert.Contains("expires=", SessionCookieHeader(reused)!, StringComparison.OrdinalIgnoreCase);

        // Reuse revoked the whole family, so the rotated cookie is dead too.
        using var afterReuse = await SendAsync("/api/auth/refresh", new RefreshRequest(null), cookieMode: true, cookie: second);
        Assert.Equal(HttpStatusCode.Unauthorized, afterReuse.StatusCode);
    }

    [Fact]
    public async Task Sign_out_with_the_cookie_revokes_the_session_and_clears_the_cookie()
    {
        using var login = await SendAsync("/api/auth/tenants/" + TenantASlug + "/login", new LoginRequest(SharedEmail, SamPasswordAtA), cookieMode: true);
        var token = CookieValue(login)!;

        using var logout = await SendAsync("/api/auth/logout", new RefreshRequest(null), cookieMode: true, cookie: token);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Contains("expires=", SessionCookieHeader(logout)!, StringComparison.OrdinalIgnoreCase);

        using var refresh = await SendAsync("/api/auth/refresh", new RefreshRequest(null), cookieMode: true, cookie: token);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    [Fact]
    public async Task A_refresh_with_neither_body_token_nor_cookie_is_unauthorized()
    {
        using var refresh = await SendAsync("/api/auth/refresh", new RefreshRequest(null), cookieMode: true);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        Assert.Null(SessionCookieHeader(refresh));
    }

    private async Task<HttpResponseMessage> SendAsync(string path, object json, bool cookieMode, string? cookie = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"http://{SlotlyApiFactory.DashboardHost}{path}"))
        {
            Content = JsonContent.Create(json),
        };

        if (cookieMode)
        {
            request.Headers.Add(BrowserSession.ModeHeader, BrowserSession.CookieMode);
        }

        if (cookie is not null)
        {
            request.Headers.Add("Cookie", $"{BrowserSession.RefreshCookie}={cookie}");
        }

        using var client = _api.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });
        return await client.SendAsync(request, Ct);
    }

    private static string? SessionCookieHeader(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.FirstOrDefault(v => v.StartsWith(BrowserSession.RefreshCookie + "=", StringComparison.Ordinal))
            : null;

    private static string? CookieValue(HttpResponseMessage response) =>
        SessionCookieHeader(response) is { } header
            ? header[(BrowserSession.RefreshCookie.Length + 1)..].Split(';')[0] // sent back as the browser would: still encoded
            : null;
}
