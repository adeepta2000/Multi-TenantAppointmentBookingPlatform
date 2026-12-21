using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Slotly.Api.Endpoints;
using Slotly.Api.Tenancy;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Application.Tenancy;
using Slotly.Domain.Tenancy;

namespace Slotly.IntegrationTests.Support;

/// <summary>A tenant created through the real signup endpoint, with its internal id for database assertions.</summary>
public sealed record ProvisionedForTest(long TenantId, SignupResponse Signup, string OwnerEmail, string Password)
{
    public string Slug => Signup.Slug;

    public string Host => SlotlyApiFactory.SubdomainOf(Signup.Slug);

    public string Token => Signup.Session.AccessToken;
}

public static class SignupClient
{
    public const string Password = "a-long-owner-passphrase";

    /// <summary>A slug no other test uses: tests share one database.</summary>
    public static string UniqueSlug(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..(prefix.Length + 9)];

    public static SignupRequest Request(
        BusinessType type = BusinessType.Salon,
        string? slug = null,
        string businessName = "Test Business",
        string timeZoneId = "Asia/Dhaka",
        string? email = null) =>
        new(businessName, email ?? $"owner-{Guid.NewGuid():N}@example.test", "+8801711000099", type, Password, timeZoneId, slug, "Nadia", "Rahman");

    public static Task<HttpResponseMessage> TrySignupAsync(this SlotlyApiFactory api, SignupRequest request, CancellationToken ct, string host = SlotlyApiFactory.DashboardHost) =>
        api.SendAsync(HttpMethod.Post, host, "/api/signup", json: request, ct: ct);

    public static async Task<ProvisionedForTest> SignupAsync(this SlotlyApiFactory api, SignupRequest request, CancellationToken ct)
    {
        using var response = await api.TrySignupAsync(request, ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"Signup failed: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(ct)}");
        var signup = (await response.Content.ReadFromJsonAsync<SignupResponse>(ct))!;

        var resolved = await api.Services.GetRequiredService<ITenantResolver>().ResolveByPublicIdAsync(signup.TenantId, ct);
        return new ProvisionedForTest(resolved!.TenantId, signup, request.Email!, request.Password!);
    }

    public static async Task<BookingPageResponse> BookingPageAsync(this SlotlyApiFactory api, string host, CancellationToken ct)
    {
        using var response = await api.SendAsync(HttpMethod.Get, host, "/api/public/booking-page", ct: ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Booking page: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(ct)}");
        return (await response.Content.ReadFromJsonAsync<BookingPageResponse>(ct))!;
    }

    /// <summary>Moves a tenant's creation instant into the past, to step outside the 7-day slug window.</summary>
    public static async Task BackdateCreationAsync(this SqlServerDatabaseFixture db, long tenantId, TimeSpan by)
    {
        await using var context = db.CreateContext(tenantId);
        var created = await context.Tenants.Select(t => t.CreatedAtUtc).SingleAsync();
        await context.Tenants.ExecuteUpdateAsync(s => s.SetProperty(t => t.CreatedAtUtc, created - by));
    }

    /// <summary>Moves a tenant's cancellation instant into the past, to reach the 30-day deletion point.</summary>
    public static async Task BackdateCancellationAsync(this SqlServerDatabaseFixture db, long tenantId, TimeSpan by)
    {
        await using var context = db.CreateContext(tenantId);
        var cancelled = await context.Tenants.Select(t => t.CancelledAtUtc).SingleAsync();
        await context.Tenants.ExecuteUpdateAsync(s => s.SetProperty(t => t.CancelledAtUtc, cancelled!.Value - by));
    }
}
