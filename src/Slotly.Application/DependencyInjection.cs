using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Slotly.Application.Abstractions.Identity;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Application.Identity;

namespace Slotly.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddSlotlyApplication(this IServiceCollection services)
    {
        // One TenantContext per scope, exposed read-only to consumers and writable only to resolvers.
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<ITenantContextSetter>(sp => sp.GetRequiredService<TenantContext>());

        // One CurrentUser per scope: anonymous until the API's principal middleware sets it. Background
        // jobs never set it, so their writes carry no actor.
        services.AddScoped<CurrentUser>();
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<CurrentUser>());
        services.AddScoped<ICurrentUserSetter>(sp => sp.GetRequiredService<CurrentUser>());
        services.TryAddScoped<ICurrentActor>(sp => sp.GetRequiredService<CurrentUser>());

        services.TryAddSingleton<IPasswordHasher>(_ => new Pbkdf2PasswordHasher());
        services.TryAddSingleton(TimeProvider.System);

        return services;
    }
}
