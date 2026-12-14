using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Slotly.Application.Abstractions.Identity;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Domain.Billing;
using Slotly.Domain.Tenancy;
using Slotly.Domain.Throwaway;
using Slotly.Infrastructure.Persistence;
using Slotly.Infrastructure.Persistence.Interceptors;

namespace Slotly.IntegrationTests.Support;

/// <summary>
/// A throwaway SQL Server database, created by applying the REAL migrations (so the migration itself
/// is under test) and seeded with two tenants, A and B. Dropped when the test run ends.
/// <para>
/// Server: <c>SLOTLY_TEST_SQLSERVER</c> if set (a connection string without a database), else LocalDB.
/// </para>
/// </summary>
public sealed class SqlServerDatabaseFixture : IAsyncLifetime
{
    private const string DefaultServer = @"Server=(localdb)\MSSQLLocalDB;Integrated Security=True;TrustServerCertificate=True";

    public SqlServerDatabaseFixture()
    {
        var builder = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("SLOTLY_TEST_SQLSERVER") ?? DefaultServer)
        {
            InitialCatalog = $"Slotly_IsolationTests_{Guid.NewGuid():N}",
        };
        ConnectionString = builder.ConnectionString;
    }

    public string ConnectionString { get; }

    public long TenantA { get; private set; }
    public long TenantB { get; private set; }

    public long CustomerOfA { get; private set; }
    public long CustomerOfB { get; private set; }
    public string CustomerOfBPublicId { get; private set; } = null!;

    // Resolution handles and credentials, for the HTTP-level suites.
    public string TenantAPublicId { get; private set; } = null!;
    public string TenantBPublicId { get; private set; } = null!;
    public const string TenantASlug = "nadia-salon";
    public const string TenantBSlug = "london-physio";
    public const string TenantADomain = "booking.nadiasalon.example";
    public const string TenantBDomain = "book.londonphysio.example";
    public const string TenantBUnverifiedDomain = "pending.londonphysio.example";
    public string ApiKeyOfA { get; private set; } = null!;
    public string ApiKeyOfB { get; private set; } = null!;
    public string RevokedApiKeyOfA { get; private set; } = null!;

    /// <summary>
    /// "Overlapping-looking" data: a customer with the SAME name and phone at both tenants, so a leak
    /// cannot hide behind different-looking rows.
    /// </summary>
    public const string LookAlikeName = "Sam Rahman";
    public const string LookAlikePhone = "+8801800000001";
    public string LookAlikeOfAPublicId { get; private set; } = null!;
    public string LookAlikeOfBPublicId { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await using (var platform = CreateContext(tenantId: null))
        {
            await platform.Database.MigrateAsync();

            var plan = Plan.Create("starter", "Starter", 19m, 190m, "USD", trialDays: 14);
            platform.Plans.Add(plan);
            await platform.SaveChangesAsync();

            var now = DateTimeOffset.UtcNow;
            var trialEnd = now.UtcDateTime.AddDays(14);
            var a = Tenant.Create(TenantASlug, "Nadia Salon", BusinessType.Salon, "owner@nadia.example", "+8801711000001",
                "Asia/Dhaka", "BDT", "bn-BD", DayOfWeek.Saturday, plan.Id, trialEnd, now);
            var b = Tenant.Create(TenantBSlug, "London Physio", BusinessType.Clinic, "owner@physio.example", "+447700900001",
                "Europe/London", "GBP", "en-GB", DayOfWeek.Monday, plan.Id, trialEnd, now);
            platform.Tenants.AddRange(a, b);
            await platform.SaveChangesAsync();

            TenantA = a.Id;
            TenantB = b.Id;
            TenantAPublicId = a.PublicId;
            TenantBPublicId = b.PublicId;
        }

        var seedA = await SeedTenantAsync(TenantA, "Alice (A)", TenantADomain);
        var seedB = await SeedTenantAsync(TenantB, "Bob (B)", TenantBDomain);
        (CustomerOfA, LookAlikeOfAPublicId, ApiKeyOfA, RevokedApiKeyOfA) = (seedA.CustomerId, seedA.LookAlikePublicId, seedA.ApiKey, seedA.RevokedApiKey);
        (CustomerOfB, CustomerOfBPublicId, LookAlikeOfBPublicId, ApiKeyOfB) = (seedB.CustomerId, seedB.PublicId, seedB.LookAlikePublicId, seedB.ApiKey);

        // B also has a custom domain that is NOT verified: it must never resolve.
        await using var asB = CreateContext(TenantB);
        asB.TenantDomains.Add(TenantDomain.Create(TenantBUnverifiedDomain, "slotly-verify-pending"));
        await asB.SaveChangesAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await using var context = CreateContext(tenantId: null);
        await context.Database.EnsureDeletedAsync();
    }

    /// <summary>A context configured exactly as production configures it, acting for <paramref name="tenantId"/>.</summary>
    public SlotlyDbContext CreateContext(long? tenantId)
    {
        var tenantContext = new TenantContext();
        if (tenantId is { } id)
        {
            tenantContext.SetTenant(id);
        }

        var options = new DbContextOptionsBuilder<SlotlyDbContext>();
        SlotlyDbContextOptions.Configure(
            options,
            ConnectionString,
            new TenantIsolationSaveChangesInterceptor(tenantContext, NullLogger<TenantIsolationSaveChangesInterceptor>.Instance),
            new AuditSaveChangesInterceptor(TimeProvider.System, new AnonymousActor()));

        return new SlotlyDbContext(options.Options, tenantContext);
    }

    private async Task<TenantSeed> SeedTenantAsync(long tenantId, string customerName, string domain)
    {
        await using var context = CreateContext(tenantId);
        var now = DateTimeOffset.UtcNow;

        var customer = ProbeCustomer.Create(customerName, "+8801700000000", now);
        customer.AddNote($"Note for {customerName}");
        context.ProbeCustomers.Add(customer);

        var lookAlike = ProbeCustomer.Create(LookAlikeName, LookAlikePhone, now);
        lookAlike.AddNote("Prefers mornings");
        context.ProbeCustomers.Add(lookAlike);

        context.TenantSettings.Add(TenantSetting.Create("booking.leadTimeMinutes", "60", SettingDataType.Integer));

        var tenantDomain = TenantDomain.Create(domain, $"slotly-verify-{tenantId}");
        tenantDomain.MarkVerified(now.UtcDateTime);
        context.TenantDomains.Add(tenantDomain);

        var (apiKey, plaintext) = ApiKey.Issue("Integration tests", now);
        var (revokedKey, revokedPlaintext) = ApiKey.Issue("Revoked", now);
        revokedKey.Revoke(now.UtcDateTime);
        context.ApiKeys.AddRange(apiKey, revokedKey);

        await context.SaveChangesAsync();

        return new TenantSeed(customer.Id, customer.PublicId, lookAlike.PublicId, plaintext, revokedPlaintext);
    }

    private sealed record TenantSeed(long CustomerId, string PublicId, string LookAlikePublicId, string ApiKey, string RevokedApiKey);
}

[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerDatabaseFixture>
{
    public const string Name = "SQL Server";
}
