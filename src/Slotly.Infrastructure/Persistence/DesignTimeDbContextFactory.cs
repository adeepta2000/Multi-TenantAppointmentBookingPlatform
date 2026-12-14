using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Slotly.Application.Abstractions.Tenancy;

namespace Slotly.Infrastructure.Persistence;

/// <summary>Used only by <c>dotnet ef</c>. No tenant is resolved: migrations are schema, not tenant data.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<SlotlyDbContext>
{
    private const string DefaultConnection =
        @"Server=(localdb)\MSSQLLocalDB;Database=Slotly;Trusted_Connection=True;TrustServerCertificate=True";

    public SlotlyDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("SLOTLY_CONNECTION_STRING") ?? DefaultConnection;
        var options = new DbContextOptionsBuilder<SlotlyDbContext>();
        SlotlyDbContextOptions.Configure(options, connectionString);
        return new SlotlyDbContext(options.Options, new TenantContext());
    }
}
