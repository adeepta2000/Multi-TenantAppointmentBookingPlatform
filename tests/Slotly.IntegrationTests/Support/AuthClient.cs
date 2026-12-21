using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Slotly.Api.Identity;

namespace Slotly.IntegrationTests.Support;

/// <summary>Signs in over the real HTTP endpoints, so tests use the tokens the API itself issues.</summary>
public static class AuthClient
{
    public static async Task<TokenResponse> LoginAsync(this SlotlyApiFactory api, string tenantSlug, string email, string password, CancellationToken ct)
    {
        using var response = await api.TryLoginAsync(tenantSlug, email, password, ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Sign-in of {email} at {tenantSlug} failed: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(ct)}");
        return (await response.Content.ReadFromJsonAsync<TokenResponse>(ct))!;
    }

    public static Task<HttpResponseMessage> TryLoginAsync(this SlotlyApiFactory api, string tenantSlug, string email, string password, CancellationToken ct, string host = SlotlyApiFactory.DashboardHost) =>
        api.SendAsync(HttpMethod.Post, host, $"/api/auth/tenants/{tenantSlug}/login", json: new LoginRequest(email, password), ct: ct);

    public static Task<HttpResponseMessage> RefreshAsync(this SlotlyApiFactory api, string refreshToken, CancellationToken ct, string host = SlotlyApiFactory.DashboardHost) =>
        api.SendAsync(HttpMethod.Post, host, "/api/auth/refresh", json: new RefreshRequest(refreshToken), ct: ct);

    public static async Task<string> PlatformLoginAsync(this SlotlyApiFactory api, SeededPlatformUser user, CancellationToken ct)
    {
        using var response = await api.SendAsync(
            HttpMethod.Post, SlotlyApiFactory.DashboardHost, "/api/platform/auth/login", json: new LoginRequest(user.Email, user.Password), ct: ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Platform sign-in failed: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(ct)}");
        return (await response.Content.ReadFromJsonAsync<PlatformTokenResponse>(ct))!.AccessToken;
    }

    public static JsonWebToken Read(string jwt) => new JsonWebTokenHandler().ReadJsonWebToken(jwt);

    /// <summary>The stable error code from a ProblemDetails body (the "code" extension).</summary>
    public static async Task<string?> ProblemCodeAsync(this HttpResponseMessage response, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return doc.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }
}
