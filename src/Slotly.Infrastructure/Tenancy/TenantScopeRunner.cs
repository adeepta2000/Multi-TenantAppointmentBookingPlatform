using Microsoft.Extensions.DependencyInjection;
using Slotly.Application.Abstractions.Tenancy;

namespace Slotly.Infrastructure.Tenancy;

/// <summary>
/// Runs work inside a NEW DI scope whose tenant context is set explicitly to one tenant: the way code
/// with no tenant of its own (platform endpoints, background jobs) touches tenant data. Everything in
/// the scope runs under that tenant's query filter and SaveChanges checks. No IgnoreQueryFilters.
/// </summary>
public sealed class TenantScopeRunner(IServiceScopeFactory scopes)
{
    public async Task<T> RunAsync<T>(long tenantId, Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextSetter>().SetTenant(tenantId);
        return await work(scope.ServiceProvider);
    }
}
