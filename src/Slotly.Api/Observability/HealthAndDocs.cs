using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.OpenApi;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Api.Observability;

/// <summary>Redis is the L2 for tenant resolution and identity caches: a round trip proves it answers.</summary>
public sealed class RedisHealthCheck(IDistributedCache cache) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await cache.GetAsync("health:probe", cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("Redis did not answer.", ex);
        }
    }
}

public static class HealthAndDocsSetup
{
    private const string ReadyTag = "ready";

    /// <summary>
    /// <c>/health/live</c>: the process is up (no dependencies; for restarts).
    /// <c>/health/ready</c>: SQL Server (and Redis, when configured) answer (for load balancers).
    /// Neither touches tenant data; the database check runs with no tenant.
    /// </summary>
    public static IServiceCollection AddSlotlyHealthChecks(this IServiceCollection services, bool hasRedis)
    {
        var checks = services.AddHealthChecks().AddDbContextCheck<SlotlyDbContext>("database", tags: [ReadyTag]);
        if (hasRedis)
        {
            checks.AddCheck<RedisHealthCheck>("redis", tags: [ReadyTag]);
        }

        return services;
    }

    public static IEndpointRouteBuilder MapSlotlyHealthChecks(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health", () => Results.Ok(new { status = "ok" })).DisableRateLimiting().AllowAnonymous().ExcludeFromDescription();

        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false, ResponseWriter = WriteAsync })
            .DisableRateLimiting().AllowAnonymous();
        app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains(ReadyTag), ResponseWriter = WriteAsync })
            .DisableRateLimiting().AllowAnonymous();
        return app;
    }

    /// <summary>Status per check, never exception details: this endpoint is anonymous.</summary>
    private static Task WriteAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json";
        return context.Response.WriteAsync(JsonSerializer.Serialize(new
        {
            status = report.Status.ToString(),
            checks = report.Entries.ToDictionary(e => e.Key, e => e.Value.Status.ToString()),
        }));
    }

    /// <summary>
    /// OpenAPI at <c>/swagger/v1/swagger.json</c> and Swagger UI at <c>/swagger</c>, when
    /// <c>Swagger:Enabled</c> is true (default: Development only). Documents both bearer schemes: a tenant
    /// token for tenant routes, a platform token for <c>/api/platform</c>. They are not interchangeable.
    /// </summary>
    public static IServiceCollection AddSlotlyOpenApi(this IServiceCollection services) =>
        services.AddOpenApi("v1", options => options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info = new OpenApiInfo
            {
                Title = "Slotly API",
                Version = "v1",
                Description = "Multi-tenant appointment booking. Tenant routes take a TENANT access token; /api/platform routes take a PLATFORM access token. Neither works in place of the other.",
            };

            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes["TenantBearer"] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Tenant-user access token from POST /api/auth/tenants/{tenant}/login (15 minutes).",
            };
            document.Components.SecuritySchemes["PlatformBearer"] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Platform-staff access token from POST /api/platform/auth/login.",
            };
            return Task.CompletedTask;
        }));

    public static WebApplication UseSlotlyOpenApi(this WebApplication app)
    {
        app.MapOpenApi("/swagger/{documentName}/swagger.json").AllowAnonymous().DisableRateLimiting();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/swagger/v1/swagger.json", "Slotly API v1");
            options.RoutePrefix = "swagger";
        });
        return app;
    }
}
