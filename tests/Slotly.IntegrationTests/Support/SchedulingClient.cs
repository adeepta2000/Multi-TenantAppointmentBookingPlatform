using System.Net.Http.Json;
using Slotly.Application.Scheduling;

namespace Slotly.IntegrationTests.Support;

/// <summary>One signed-in user calling the scheduling endpoints from the dashboard.</summary>
public sealed class SchedulingClient(SlotlyApiFactory api, string token)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null) =>
        api.SendAsync(method, SlotlyApiFactory.DashboardHost, path, bearer: token, json: body, ct: Ct);

    public Task<T> GetAsync<T>(string path) => ReadAsync<T>(HttpMethod.Get, path, null);

    public Task<T> PostAsync<T>(string path, object body) => ReadAsync<T>(HttpMethod.Post, path, body);

    public Task<T> PutAsync<T>(string path, object body) => ReadAsync<T>(HttpMethod.Put, path, body);

    /// <summary>The status and problem code of a call that is expected to be refused.</summary>
    public async Task<(int Status, string? Code)> RefusedAsync(HttpMethod method, string path, object? body = null)
    {
        using var response = await SendAsync(method, path, body);
        Assert.False(response.IsSuccessStatusCode, $"{method} {path} should have been refused.");
        return ((int)response.StatusCode, await response.ProblemCodeAsync(Ct));
    }

    public async Task<LocationView> OnlyLocationAsync() => Assert.Single(await GetAsync<List<LocationView>>("/api/locations"));

    public async Task<StaffView> OnlyStaffAsync() => Assert.Single(await GetAsync<List<StaffView>>("/api/staff"));

    private async Task<T> ReadAsync<T>(HttpMethod method, string path, object? body)
    {
        using var response = await SendAsync(method, path, body);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }
}
