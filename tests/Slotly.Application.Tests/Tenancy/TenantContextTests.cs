using Microsoft.Extensions.DependencyInjection;
using Slotly.Application.Abstractions.Tenancy;

namespace Slotly.Application.Tests.Tenancy;

public sealed class TenantContextTests
{
    [Fact]
    public void An_unresolved_context_has_no_tenant_and_refuses_to_pretend()
    {
        var context = new TenantContext();

        Assert.False(context.IsResolved);
        Assert.Null(context.TenantId);
        Assert.Throws<TenantNotResolvedException>(() => context.RequiredTenantId);
    }

    [Fact]
    public void Setting_the_tenant_resolves_it()
    {
        var context = new TenantContext();

        context.SetTenant(42);

        Assert.True(context.IsResolved);
        Assert.Equal(42, context.TenantId);
        Assert.Equal(42, context.RequiredTenantId);
    }

    [Fact]
    public void Setting_the_same_tenant_twice_is_harmless()
    {
        var context = new TenantContext();
        context.SetTenant(42);

        context.SetTenant(42);

        Assert.Equal(42, context.TenantId);
    }

    [Fact]
    public void A_scope_can_never_switch_to_another_tenant()
    {
        var context = new TenantContext();
        context.SetTenant(42);

        Assert.Throws<TenantIsolationViolationException>(() => context.SetTenant(43));
        Assert.Equal(42, context.TenantId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Non_positive_tenant_ids_are_rejected(long id) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new TenantContext().SetTenant(id));

    [Fact]
    public void Reader_and_setter_are_the_same_instance_within_a_scope_and_separate_across_scopes()
    {
        using var provider = new ServiceCollection().AddSlotlyApplication().BuildServiceProvider(validateScopes: true);

        using (var scope = provider.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantContextSetter>().SetTenant(7);
            Assert.Equal(7, scope.ServiceProvider.GetRequiredService<ITenantContext>().TenantId);
        }

        using (var other = provider.CreateScope())
        {
            Assert.False(other.ServiceProvider.GetRequiredService<ITenantContext>().IsResolved);
        }
    }
}
