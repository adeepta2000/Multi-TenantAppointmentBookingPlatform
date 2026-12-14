using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Domain.Billing;
using Slotly.Domain.Tenancy;
using Slotly.Domain.Throwaway;
using Slotly.Infrastructure.Persistence.TenantIsolation;

namespace Slotly.Infrastructure.Persistence;

public sealed class SlotlyDbContext(DbContextOptions<SlotlyDbContext> options, ITenantContext tenantContext)
    : DbContext(options)
{
    /// <summary>
    /// The tenant every query filter compares against. Read per query from this instance's tenant
    /// context; null (no tenant) matches no rows.
    /// </summary>
    public long? CurrentTenantId => tenantContext.TenantId;

    // Platform / tenancy
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<TenantDomain> TenantDomains => Set<TenantDomain>();
    public DbSet<TenantSetting> TenantSettings => Set<TenantSetting>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<Plan> Plans => Set<Plan>();

    // THROWAWAY phase-1 probes; removed when the real tenant entities arrive.
    public DbSet<ProbeCustomer> ProbeCustomers => Set<ProbeCustomer>();
    public DbSet<ProbeNote> ProbeNotes => Set<ProbeNote>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SlotlyDbContext).Assembly);

        // LAYER 1. Runs last so it sees every entity the configurations above registered.
        TenantIsolationModelConvention.Apply(modelBuilder, this);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Instants are UTC in datetime2 (Rule 2). Values read back are marked Kind=Utc.
        configurationBuilder.Properties<DateTime>()
            .HaveColumnType("datetime2")
            .HaveConversion<UtcDateTimeConverter>();

        // Money (Rule: DECIMAL(18,2)).
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : DateTime.SpecifyKind(v, DateTimeKind.Utc),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}
