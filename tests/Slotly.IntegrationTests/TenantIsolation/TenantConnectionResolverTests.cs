using Slotly.Infrastructure.Persistence.Connections;

namespace Slotly.IntegrationTests.TenantIsolation;

public sealed class TenantConnectionResolverTests
{
    [Fact]
    public void Every_tenant_and_platform_work_share_one_database()
    {
        var resolver = new SharedDatabaseConnectionResolver("Server=db;Database=Slotly");

        Assert.Equal("Server=db;Database=Slotly", resolver.ResolveConnectionString(1));
        Assert.Equal("Server=db;Database=Slotly", resolver.ResolveConnectionString(2));
        Assert.Equal("Server=db;Database=Slotly", resolver.ResolveConnectionString(null));
    }
}
