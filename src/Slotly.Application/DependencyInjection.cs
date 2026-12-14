using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Slotly.Application.Abstractions.Identity;
using Slotly.Application.Abstractions.Tenancy;

namespace Slotly.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddSlotlyApplication(this IServiceCollection services)
    {
        // One TenantContext per scope, exposed read-only to consumers and writable only to resolvers.
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<ITenantContextSetter>(sp => sp.GetRequiredService<TenantContext>());

        services.TryAddScoped<ICurrentActor, AnonymousActor>();
        services.TryAddSingleton(TimeProvider.System);

        return services;
    }
}
