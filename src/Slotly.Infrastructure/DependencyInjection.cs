using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Infrastructure.Persistence;
using Slotly.Infrastructure.Persistence.Connections;
using Slotly.Infrastructure.Identity;
using Slotly.Infrastructure.Persistence.Interceptors;
using Slotly.Infrastructure.Tenancy;

namespace Slotly.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddSlotlyInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Slotly")
            ?? throw new InvalidOperationException("Connection string 'ConnectionStrings:Slotly' is not configured.");

        // Escape hatch (spec §2.2): every tenant shares one database today.
        services.AddSingleton<ITenantConnectionResolver>(new SharedDatabaseConnectionResolver(connectionString));

        services.AddScoped<TenantIsolationSaveChangesInterceptor>();
        services.AddScoped<AuditSaveChangesInterceptor>();

        // Options are built per scope, after tenant resolution, so the connection resolver sees the
        // resolved tenant. Interceptor order matters: isolation is enforced before audit stamping.
        services.AddDbContext<SlotlyDbContext>((sp, options) =>
        {
            var tenantId = sp.GetRequiredService<ITenantContext>().TenantId;
            var resolved = sp.GetRequiredService<ITenantConnectionResolver>().ResolveConnectionString(tenantId);
            SlotlyDbContextOptions.Configure(
                options,
                resolved,
                [
                    sp.GetRequiredService<TenantIsolationSaveChangesInterceptor>(),
                    sp.GetRequiredService<AuditSaveChangesInterceptor>(),
                ]);
        });

        AddTenantResolution(services, configuration);
        AddIdentity(services);

        return services;
    }

    private static void AddIdentity(IServiceCollection services)
    {
        services.AddSingleton<TenantScopeRunner>();
        services.AddSingleton<IdentitySecurityLog>();
        services.AddSingleton<TenantUserStateCache>();
        services.AddSingleton<PlatformUserStateCache>();
        services.AddSingleton<ImpersonationSessionStore>();
        services.AddSingleton<PlatformAuditWriter>();

        // Scoped, and resolved only AFTER the request's tenant is bound (they use the request's DbContext).
        services.AddScoped<TenantAuthService>();
        services.AddScoped<TenantDirectoryService>();
        services.AddScoped<TenantIdentityProvisioner>();
        services.AddScoped<PlatformAuthService>();
        services.AddScoped<PlatformUserProvisioner>();
        services.AddScoped<ImpersonationService>();
    }

    /// <summary>True when a Redis connection string is configured (the L2 for every cache).</summary>
    public static bool HasRedis(IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration.GetConnectionString("Redis"));

    private static void AddTenantResolution(IServiceCollection services, IConfiguration configuration)
    {
        // HybridCache uses whatever IDistributedCache is registered as its L2. With Redis configured,
        // resolution is shared across API instances; without it (local dev, tests) it is in-process only.
        if (HasRedis(configuration))
        {
            services.AddStackExchangeRedisCache(options =>
            {
                options.Configuration = configuration.GetConnectionString("Redis");
                options.InstanceName = "slotly:";
            });
        }

        services.AddHybridCache();
        services.AddSingleton<ITenantResolutionStore, TenantResolutionStore>();
        services.AddSingleton<ITenantResolver, CachedTenantResolver>();
    }
}
