using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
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
public sealed class SlotlyApiFactory(
    SqlServerDatabaseFixture db, IReadOnlyDictionary<string, string?>? settings = null, Action<IServiceCollection>? services = null)
    : WebApplicationFactory<Program>
{
    public const string Issuer = "https://api.slotly.test";
    public const string Audience = "slotly-dashboard-test";
    public const string DashboardHost = "app.slotly.io";
    public const string ApiHost = "api.slotly.io";

    public const string PlatformAudience = "slotly-platform-test";

    /// <summary>The key the API trusts for TENANT tokens. Forgeries use anything else.</summary>
    public static readonly byte[] SigningKey = RandomNumberGenerator.GetBytes(32);

    /// <summary>The key the API trusts for PLATFORM tokens: a different key from tenant tokens.</summary>
    public static readonly byte[] PlatformSigningKey = RandomNumberGenerator.GetBytes(32);

    public CapturingLoggerProvider Logs { get; } = new();

    public SqlServerDatabaseFixture Db => db;

    public CountingTenantResolutionStore ResolutionStore => Services.GetRequiredService<CountingTenantResolutionStore>();

    /// <summary>TestServer leaves the remote address empty; every test request comes from this documentation address.</summary>
    public const string TestRemoteIp = "203.0.113.7";

    public static string SubdomainOf(string slug) => $"{slug}.slotly.app";

    /// <summary>Branding uploads land in a per-run temp folder, never in the repository.</summary>
    public static readonly string BrandingRoot = Path.Combine(Path.GetTempPath(), "slotly-tests", "branding", Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        // UseSetting lands before Program.cs reads configuration.
        builder.UseSetting("ConnectionStrings:Slotly", db.ConnectionString);
        builder.UseSetting("ConnectionStrings:Redis", string.Empty);
        builder.UseSetting("Authentication:Jwt:Issuer", Issuer);
        builder.UseSetting("Authentication:Jwt:Audience", Audience);
        builder.UseSetting("Authentication:Jwt:SigningKey", Convert.ToBase64String(SigningKey));
        builder.UseSetting("Authentication:PlatformJwt:Audience", PlatformAudience);
        builder.UseSetting("Authentication:PlatformJwt:SigningKey", Convert.ToBase64String(PlatformSigningKey));
        builder.UseSetting("Swagger:Enabled", "true");
        builder.UseSetting("Tenancy:Hosts:BookingRootDomain", "slotly.app");

        // Generous by default so the isolation suite never trips the limiter; the rate-limit tests lower it.
        builder.UseSetting("RateLimiting:Tenant:PermitLimit", "100000");
        builder.UseSetting("RateLimiting:Anonymous:PermitLimit", "100000");
        builder.UseSetting("RateLimiting:TenantLogin:PermitLimit", "100000");
        builder.UseSetting("RateLimiting:PlatformLogin:PermitLimit", "100000");
        builder.UseSetting("RateLimiting:Signup:PermitLimit", "100000");
        builder.UseSetting("Storage:Branding:RootPath", BrandingRoot);

        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(logging => logging.AddProvider(Logs));

        builder.ConfigureTestServices(registrations =>
        {
            registrations.RemoveAll<ITenantResolutionStore>();
            registrations.AddSingleton<TenantResolutionStore>();
            registrations.AddSingleton(sp => new CountingTenantResolutionStore(sp.GetRequiredService<TenantResolutionStore>()));
            registrations.AddSingleton<ITenantResolutionStore>(sp => sp.GetRequiredService<CountingTenantResolutionStore>());
            registrations.AddSingleton<IStartupFilter, TestRemoteIpStartupFilter>();
            services?.Invoke(registrations);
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
        return Explain(await client.SendAsync(request, ct));
    }

    /// <summary>The API hides the cause of a 500 from its callers; the test's output shows it.</summary>
    public HttpResponseMessage Explain(HttpResponseMessage response)
    {
        if (response.StatusCode == System.Net.HttpStatusCode.InternalServerError)
        {
            TestContext.Current.TestOutputHelper?.WriteLine($"{response.RequestMessage?.RequestUri} gave a 500. The latest exception logged: {Logs.LatestException}");
        }

        return response;
    }
}

/// <summary>Gives every test request a remote IP, so what the API records about the caller's address can be asserted.</summary>
internal sealed class TestRemoteIpStartupFilter : IStartupFilter
{
    public Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> Configure(Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextMiddleware) =>
        {
            context.Connection.RemoteIpAddress ??= System.Net.IPAddress.Parse(SlotlyApiFactory.TestRemoteIp);
            return nextMiddleware(context);
        });
        next(app);
    };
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

    public Task<bool> SlugExistsAsync(string slug, CancellationToken cancellationToken)
    {
        _calls.Enqueue("slug-exists:" + slug);
        return inner.SlugExistsAsync(slug, cancellationToken);
    }
}

public sealed record CapturedLog(string Category, LogLevel Level, EventId EventId, string Message);

public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<CapturedLog> _entries = new();

    public IReadOnlyCollection<CapturedLog> Entries => _entries;

    public Exception? LatestException { get; private set; }

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, this);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(string category, CapturingLoggerProvider sink) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            sink._entries.Enqueue(new CapturedLog(category, logLevel, eventId, formatter(state, exception)));
            sink.LatestException = logLevel >= LogLevel.Error && exception is not null ? exception : sink.LatestException;
        }
    }
}

/// <summary>One API host per test class, over the shared SQL Server fixture (xUnit v3 class fixtures may take collection fixtures).</summary>
public sealed class SlotlyApiFixture(SqlServerDatabaseFixture db) : IAsyncDisposable
{
    public SlotlyApiFactory Api { get; } = new(db);

    public ValueTask DisposeAsync() => Api.DisposeAsync();
}
