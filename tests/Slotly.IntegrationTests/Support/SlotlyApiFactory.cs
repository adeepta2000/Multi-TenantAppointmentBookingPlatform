using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Slotly.Api.Tenancy;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Infrastructure.Tenancy;

namespace Slotly.IntegrationTests.Support;

/// <summary>
/// The real API (real pipeline, real middleware order, real EF model and interceptors) over the
/// fixture's SQL Server database. Only test infrastructure is swapped in: a JWT signing key, captured
/// logs, and a call counter around the tenant-resolution store.
/// </summary>
public sealed class SlotlyApiFactory(SqlServerDatabaseFixture db, IReadOnlyDictionary<string, string?>? settings = null)
    : WebApplicationFactory<Program>
{
    public const string Issuer = "https://api.slotly.test";
    public const string Audience = "slotly-dashboard-test";
    public const string DashboardHost = "app.slotly.io";
    public const string ApiHost = "api.slotly.io";

    /// <summary>The key the API trusts. Forgeries use anything else.</summary>
    public static readonly byte[] SigningKey = RandomNumberGenerator.GetBytes(32);

    public CapturingLoggerProvider Logs { get; } = new();

    public SqlServerDatabaseFixture Db => db;

    public CountingTenantResolutionStore ResolutionStore => Services.GetRequiredService<CountingTenantResolutionStore>();

    public static string SubdomainOf(string slug) => $"{slug}.slotly.app";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        // UseSetting lands before Program.cs reads configuration.
        builder.UseSetting("ConnectionStrings:Slotly", db.ConnectionString);
        builder.UseSetting("ConnectionStrings:Redis", string.Empty);
        builder.UseSetting("Authentication:Jwt:Issuer", Issuer);
        builder.UseSetting("Authentication:Jwt:Audience", Audience);
        builder.UseSetting("Authentication:Jwt:SigningKey", Convert.ToBase64String(SigningKey));
        builder.UseSetting("Tenancy:Hosts:BookingRootDomain", "slotly.app");

        // Generous by default so the isolation suite never trips the limiter; the rate-limit tests lower it.
        builder.UseSetting("RateLimiting:Tenant:PermitLimit", "100000");
        builder.UseSetting("RateLimiting:Anonymous:PermitLimit", "100000");

        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(logging => logging.AddProvider(Logs));

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ITenantResolutionStore>();
            services.AddSingleton<TenantResolutionStore>();
            services.AddSingleton(sp => new CountingTenantResolutionStore(sp.GetRequiredService<TenantResolutionStore>()));
            services.AddSingleton<ITenantResolutionStore>(sp => sp.GetRequiredService<CountingTenantResolutionStore>());
        });
    }

    /// <summary>Sends a request to <paramref name="host"/>, optionally with a bearer token and/or an API key.</summary>
    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string host,
        string path,
        string? bearer = null,
        string? apiKey = null,
        object? json = null,
        CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(method, new Uri($"http://{host}{path}"));
        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        if (apiKey is not null)
        {
            request.Headers.Add(TenantResolutionMiddleware.ApiKeyHeader, apiKey);
        }

        if (json is not null)
        {
            request.Content = JsonContent.Create(json);
        }

        using var client = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        return await client.SendAsync(request, ct);
    }
}

/// <summary>Counts database lookups behind the resolution cache: proof that a warm request costs none.</summary>
public sealed class CountingTenantResolutionStore(ITenantResolutionStore inner) : ITenantResolutionStore
{
    private readonly ConcurrentQueue<string> _calls = new();

    public IReadOnlyCollection<string> Calls => _calls;

    public int CountFor(string lookup) => _calls.Count(c => c == lookup);

    public Task<ResolvedTenant?> FindByCustomDomainAsync(string host, CancellationToken cancellationToken)
    {
        _calls.Enqueue("domain:" + host);
        return inner.FindByCustomDomainAsync(host, cancellationToken);
    }

    public Task<ResolvedTenant?> FindBySlugAsync(string slug, CancellationToken cancellationToken)
    {
        _calls.Enqueue("slug:" + slug);
        return inner.FindBySlugAsync(slug, cancellationToken);
    }

    public Task<ApiKeyRecord?> FindApiKeyAsync(string keyPrefix, CancellationToken cancellationToken)
    {
        _calls.Enqueue("apikey:" + keyPrefix);
        return inner.FindApiKeyAsync(keyPrefix, cancellationToken);
    }

    public Task<ResolvedTenant?> FindByPublicIdAsync(string tenantPublicId, CancellationToken cancellationToken)
    {
        _calls.Enqueue("public-id:" + tenantPublicId);
        return inner.FindByPublicIdAsync(tenantPublicId, cancellationToken);
    }
}

public sealed record CapturedLog(string Category, LogLevel Level, EventId EventId, string Message);

public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<CapturedLog> _entries = new();

    public IReadOnlyCollection<CapturedLog> Entries => _entries;

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, _entries);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(string category, ConcurrentQueue<CapturedLog> sink) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            sink.Enqueue(new CapturedLog(category, logLevel, eventId, formatter(state, exception)));
    }
}

/// <summary>One API host per test class, over the shared SQL Server fixture (xUnit v3 class fixtures may take collection fixtures).</summary>
public sealed class SlotlyApiFixture(SqlServerDatabaseFixture db) : IAsyncDisposable
{
    public SlotlyApiFactory Api { get; } = new(db);

    public ValueTask DisposeAsync() => Api.DisposeAsync();
}
