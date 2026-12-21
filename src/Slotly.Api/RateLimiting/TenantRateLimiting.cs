using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Slotly.Api.Tenancy;
using Slotly.Application.Abstractions.Tenancy;

namespace Slotly.Api.RateLimiting;

/// <summary>A sliding-window limit: at most <see cref="PermitLimit"/> requests in any <see cref="Window"/>.</summary>
public sealed record TenantRateLimit(int PermitLimit, TimeSpan Window);

/// <summary>
/// Chooses a tenant's request limit. Today every plan gets the configured default; phase 9 replaces
/// this with a PlanLimits lookup. The partition key includes the plan, so a plan change takes effect
/// on the next request instead of waiting for the old limiter to be evicted.
/// </summary>
public interface ITenantRateLimitPolicy
{
    TenantRateLimit For(ResolvedTenant tenant);
}

/// <summary>Configuration section <c>RateLimiting</c>.</summary>
public sealed class RateLimitingOptions
{
    public const string Section = "RateLimiting";

    /// <summary>Per tenant, across all of that tenant's traffic (booking page, dashboard, API keys).</summary>
    public LimitOptions Tenant { get; set; } = new() { PermitLimit = 600, WindowSeconds = 60 };

    /// <summary>Requests with no resolved tenant (platform routes, unknown hosts), per client IP.</summary>
    public LimitOptions Anonymous { get; set; } = new() { PermitLimit = 120, WindowSeconds = 60 };

    /// <summary>
    /// Tenant sign-in attempts, per TENANT (the tenant named in the sign-in route), on top of the
    /// per-account lockout. Stops a password spray across one business's accounts.
    /// </summary>
    public LimitOptions TenantLogin { get; set; } = new() { PermitLimit = 20, WindowSeconds = 60 };

    /// <summary>Platform-staff sign-in attempts, per client IP.</summary>
    public LimitOptions PlatformLogin { get; set; } = new() { PermitLimit = 10, WindowSeconds = 60 };

    /// <summary>Signup and slug checks, per client IP: a real owner signs up once, a script signs up thousands.</summary>
    public LimitOptions Signup { get; set; } = new() { PermitLimit = 30, WindowSeconds = 600 };

    public sealed class LimitOptions
    {
        public int PermitLimit { get; set; }
        public int WindowSeconds { get; set; }

        public TenantRateLimit ToLimit() => new(PermitLimit, TimeSpan.FromSeconds(WindowSeconds));
    }
}

public sealed class ConfiguredTenantRateLimitPolicy(IOptions<RateLimitingOptions> options) : ITenantRateLimitPolicy
{
    public TenantRateLimit For(ResolvedTenant tenant) => options.Value.Tenant.ToLimit();
}

public static class TenantRateLimitingSetup
{
    /// <summary>Endpoint policy for tenant sign-in, partitioned by the tenant in the route.</summary>
    public const string TenantLoginPolicy = "tenant-login";

    /// <summary>Endpoint policy for platform sign-in, partitioned by client IP.</summary>
    public const string PlatformLoginPolicy = "platform-login";

    /// <summary>Endpoint policy for signup and slug-availability checks, partitioned by client IP.</summary>
    public const string SignupPolicy = "signup";

    /// <summary>The route value naming the tenant in sign-in routes.</summary>
    public const string TenantRouteValue = "tenant";

    private const int SegmentsPerWindow = 6;

    /// <summary>
    /// Partitions the ASP.NET Core rate limiter by RESOLVED TENANT (spec §2.2), so one tenant hammering an
    /// endpoint exhausts only its own partition and cannot degrade the other tenants. Runs after tenant
    /// resolution, so dashboard requests are partitioned by their JWT's tenant too.
    /// </summary>
    public static IServiceCollection AddSlotlyRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RateLimitingOptions>(configuration.GetSection(RateLimitingOptions.Section));
        services.AddSingleton<ITenantRateLimitPolicy, ConfiguredTenantRateLimitPolicy>();

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                if (context.GetTenantResolution()?.Tenant is { } tenant)
                {
                    var limit = context.RequestServices.GetRequiredService<ITenantRateLimitPolicy>().For(tenant);
                    return RateLimitPartition.GetSlidingWindowLimiter(
                        $"tenant:{tenant.TenantId}:plan:{tenant.PlanId}",
                        _ => SlidingWindow(limit));
                }

                var anonymous = context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value.Anonymous.ToLimit();
                var client = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetSlidingWindowLimiter($"anonymous:{client}", _ => SlidingWindow(anonymous));
            });

            limiter.AddPolicy(TenantLoginPolicy, context =>
            {
                // Partitioned by the tenant the sign-in names (its normalised slug), read from the route
                // BEFORE that tenant is resolved. Malformed slugs share one bucket.
                var limit = context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value.TenantLogin.ToLimit();
                var slug = LoginPartition(context.GetRouteValue(TenantRouteValue) as string);
                return RateLimitPartition.GetSlidingWindowLimiter($"login:tenant:{slug}", _ => SlidingWindow(limit));
            });

            limiter.AddPolicy(PlatformLoginPolicy, context =>
            {
                var limit = context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value.PlatformLogin.ToLimit();
                var client = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetSlidingWindowLimiter($"login:platform:{client}", _ => SlidingWindow(limit));
            });

            limiter.AddPolicy(SignupPolicy, context =>
            {
                var limit = context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value.Signup.ToLimit();
                var client = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetSlidingWindowLimiter($"signup:{client}", _ => SlidingWindow(limit));
            });

            limiter.OnRejected = (rejected, _) => WriteRejectionAsync(rejected.HttpContext, rejected.Lease);
        });

        return services;
    }

    private static string LoginPartition(string? routeSlug)
    {
        try
        {
            return routeSlug is null ? "(none)" : Domain.Tenancy.TenantSlug.Normalize(routeSlug);
        }
        catch (Domain.Common.DomainException)
        {
            return "(invalid)";
        }
    }

    private static SlidingWindowRateLimiterOptions SlidingWindow(TenantRateLimit limit) => new()
    {
        PermitLimit = limit.PermitLimit,
        Window = limit.Window,
        SegmentsPerWindow = SegmentsPerWindow,
        QueueLimit = 0,
        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
    };

    /// <summary>A 429 that names the limit and, for a tenant, the upgrade path (BR-12). Never a silent failure.</summary>
    private static async ValueTask WriteRejectionAsync(HttpContext context, RateLimitLease lease)
    {
        if (lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        IResult problem;
        if (context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName is TenantLoginPolicy or PlatformLoginPolicy)
        {
            problem = TypedResults.Problem(
                statusCode: StatusCodes.Status429TooManyRequests,
                title: "Too Many Requests",
                detail: "Too many sign-in attempts. Wait a minute and try again.",
                extensions: new Dictionary<string, object?> { ["code"] = "auth.too_many_attempts" });
        }
        else if (context.GetTenantResolution()?.Tenant is { } tenant)
        {
            var limit = context.RequestServices.GetRequiredService<ITenantRateLimitPolicy>().For(tenant);
            problem = TypedResults.Problem(
                statusCode: StatusCodes.Status429TooManyRequests,
                title: "Too Many Requests",
                detail: $"This business has reached its request limit of {limit.PermitLimit} requests per {limit.Window.TotalSeconds:0} seconds. " +
                        "Wait and retry, or move to a higher plan for a higher limit.",
                extensions: new Dictionary<string, object?>
                {
                    ["limit"] = "requests_per_window",
                    ["permitLimit"] = limit.PermitLimit,
                    ["windowSeconds"] = (int)limit.Window.TotalSeconds,
                });
        }
        else
        {
            problem = TypedResults.Problem(
                statusCode: StatusCodes.Status429TooManyRequests,
                title: "Too Many Requests",
                detail: "Too many requests from this client. Wait and retry.");
        }

        await problem.ExecuteAsync(context);
    }
}
