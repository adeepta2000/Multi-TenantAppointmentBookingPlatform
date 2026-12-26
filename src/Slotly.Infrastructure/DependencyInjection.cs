using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Slotly.Application.Abstractions.Storage;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Application.Bookings;
using Slotly.Application.Scheduling;
using Slotly.Infrastructure.Bookings;
using Slotly.Infrastructure.Persistence;
using Slotly.Infrastructure.Persistence.Connections;
using Slotly.Infrastructure.Identity;
using Slotly.Infrastructure.Persistence.Interceptors;
using Slotly.Infrastructure.Scheduling;
using Slotly.Infrastructure.Scheduling.Availability;
using Slotly.Infrastructure.Storage;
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
        services.AddScoped<AvailabilityInvalidationInterceptor>();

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
                    sp.GetRequiredService<AvailabilityInvalidationInterceptor>(),
                ]);
        });

        AddTenantResolution(services, configuration);
        AddIdentity(services);
        AddTenancy(services, configuration);
        AddScheduling(services);
        AddBookings(services);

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

    private static void AddTenancy(IServiceCollection services, IConfiguration configuration)
    {
        var brandingRoot = configuration[$"{BrandingStorageOptions.Section}:{nameof(BrandingStorageOptions.RootPath)}"] is { Length: > 0 } root
            ? root
            : new BrandingStorageOptions().RootPath;
        services.AddSingleton<IBrandingAssetStore>(sp => new LocalBrandingAssetStore(brandingRoot, sp.GetRequiredService<TimeProvider>()));

        // Provisioning creates its own scope (it is where a tenant is born); the rest run in the request's
        // scope, after its tenant is bound.
        services.AddSingleton<TenantProvisioningService>();
        services.AddScoped<TenantAdministrationService>();
        services.AddScoped<TenantLifecycleService>();
        services.AddScoped<TenantDataPurger>();
        services.AddScoped<TenantDataExporter>();
    }

    private static void AddScheduling(IServiceCollection services)
    {
        services.AddScoped<LocationService>();
        services.AddScoped<ServiceCatalogService>();
        services.AddScoped<ResourceService>();
        services.AddScoped<StaffAccess>();
        services.AddScoped<StaffDirectoryService>();
        services.AddScoped<StaffScheduleService>();

        services.AddSingleton<SlotCacheVersion>();
        services.AddScoped<AvailabilityInputLoader>();
        services.AddScoped<IAvailabilityQuery, AvailabilityService>();
    }

    private static void AddBookings(IServiceCollection services)
    {
        services.AddSingleton(new BookingLockOptions());
        services.AddScoped<BookingSlotLock>();
        services.AddScoped<SlotReservation>();
        services.AddScoped<BookingReader>();
        services.AddScoped<BookingService>();
        services.AddScoped<BookingDeskService>();
        services.AddScoped<IDepositPayments, NoDepositPaymentsYet>();

        // What the Scheduling module may know about bookings (BR-14, BR-02).
        services.AddScoped<IStaffBookingReader, BookingOccupancy>();
        services.AddScoped<IBookingOccupancySource, BookingOccupancy>();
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
        else
        {
            // One process, one memory. HybridCache recognises this one and does not use it as a second level.
            services.AddDistributedMemoryCache();
        }

        services.AddHybridCache();
        services.AddSingleton<ITenantResolutionStore, TenantResolutionStore>();
        services.AddSingleton<CachedTenantResolver>();
        services.AddSingleton<ITenantResolver>(sp => sp.GetRequiredService<CachedTenantResolver>());
        services.AddSingleton<ITenantResolutionCache>(sp => sp.GetRequiredService<CachedTenantResolver>());
    }
}
