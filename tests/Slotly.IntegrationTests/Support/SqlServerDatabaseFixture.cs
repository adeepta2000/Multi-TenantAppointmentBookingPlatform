using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Slotly.Application.Abstractions.Identity;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Application.Identity;
using Slotly.Domain.Billing;
using Slotly.Domain.Identity;
using Slotly.Domain.Platform;
using Slotly.Domain.Scheduling;
using Slotly.Domain.Tenancy;
using Slotly.Domain.Throwaway;
using Slotly.Infrastructure.Identity;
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

    // ------------------------------------------------------------------------------------------
    // Identity seed (phase 2). Every user below is a real row; tokens in tests name real users.
    // ------------------------------------------------------------------------------------------

    /// <summary>The SAME email holds an account at Tenant A and at Tenant B, with different passwords.</summary>
    public const string SharedEmail = "sam@shared.example";

    public const string SamPasswordAtA = "sam-at-nadia-salon-1";
    public const string SamPasswordAtB = "sam-at-london-physio-2";

    /// <summary>The bookable staff member the Staff-role user of A is linked to (FR-9.6 "own").</summary>
    public long LinkedStaffMemberId { get; private set; }

    public static readonly IPasswordHasher Hasher = new Pbkdf2PasswordHasher();

    public SeededUser OwnerOfA { get; private set; } = null!;
    public SeededUser AdminOfA { get; private set; } = null!;
    public SeededUser ManagerOfA { get; private set; } = null!;
    public SeededUser StaffOfA { get; private set; } = null!;
    public SeededUser UnlinkedStaffOfA { get; private set; } = null!;
    public SeededUser SamAtA { get; private set; } = null!;
    public SeededUser OwnerOfB { get; private set; } = null!;
    public SeededUser SamAtB { get; private set; } = null!;
    public SeededUser StaffOfB { get; private set; } = null!;

    /// <summary>A custom (non-system) role at each tenant, assigned to nobody.</summary>
    public string CustomRoleOfAPublicId { get; private set; } = null!;
    public string CustomRoleOfBPublicId { get; private set; } = null!;

    public SeededPlatformUser SuperAdmin { get; private set; } = null!;
    public SeededPlatformUser Support { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await using (var platform = CreateContext(tenantId: null))
        {
            await platform.Database.MigrateAsync();

            // Seeded by the migration: the plan self-serve signups start on.
            var plan = await platform.Plans.SingleAsync(p => p.Code == Plan.StarterCode);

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
        await using (var asB = CreateContext(TenantB))
        {
            asB.TenantDomains.Add(TenantDomain.Create(TenantBUnverifiedDomain, "slotly-verify-pending"));
            await asB.SaveChangesAsync();
        }

        await SeedIdentityAsync();
    }

    private async Task SeedIdentityAsync()
    {
        OwnerOfA = await CreateTenantUserAsync(TenantA, "owner@nadia.example", "owner-of-nadia-salon", SystemRoles.Owner, isOwner: true);
        AdminOfA = await CreateTenantUserAsync(TenantA, "admin@nadia.example", "admin-of-nadia-salon", SystemRoles.Admin);
        ManagerOfA = await CreateTenantUserAsync(TenantA, "manager@nadia.example", "manager-of-nadia-salon", SystemRoles.Manager);
        LinkedStaffMemberId = await CreateStaffMemberAsync(TenantA, "Rima");
        StaffOfA = await CreateTenantUserAsync(TenantA, "staff@nadia.example", "staff-of-nadia-salon", SystemRoles.Staff, staffMemberId: LinkedStaffMemberId);
        UnlinkedStaffOfA = await CreateTenantUserAsync(TenantA, "unlinked@nadia.example", "unlinked-at-nadia-salon", SystemRoles.Staff);
        SamAtA = await CreateTenantUserAsync(TenantA, SharedEmail, SamPasswordAtA, SystemRoles.Manager);

        OwnerOfB = await CreateTenantUserAsync(TenantB, "owner@physio.example", "owner-of-london-physio", SystemRoles.Owner, isOwner: true);
        SamAtB = await CreateTenantUserAsync(TenantB, SharedEmail, SamPasswordAtB, SystemRoles.Staff);
        StaffOfB = await CreateTenantUserAsync(TenantB, "staff@physio.example", "staff-of-london-physio", SystemRoles.Staff);

        CustomRoleOfAPublicId = await CreateCustomRoleAsync(TenantA, "Front desk (A)", [Permissions.CalendarViewAll]);
        CustomRoleOfBPublicId = await CreateCustomRoleAsync(TenantB, "Front desk (B)", [Permissions.CalendarViewAll]);

        SuperAdmin = await CreatePlatformUserAsync("root@slotly.example", "platform-super-admin-1", PlatformRole.SuperAdmin);
        Support = await CreatePlatformUserAsync("support@slotly.example", "platform-support-agent-1", PlatformRole.Support);

        TestTokens.RegisterDefaultSubject(TenantAPublicId, OwnerOfA.PublicId);
        TestTokens.RegisterDefaultSubject(TenantBPublicId, OwnerOfB.PublicId);
    }

    /// <summary>Creates a tenant user with a system role, exactly as provisioning does. Tests that change a user create their own.</summary>
    public async Task<SeededUser> CreateTenantUserAsync(
        long tenantId, string email, string password, string systemRole, bool isOwner = false, long? staffMemberId = null)
    {
        var tenantContext = new TenantContext();
        tenantContext.SetTenant(tenantId);
        await using var context = CreateContext(tenantId);
        var provisioner = new TenantIdentityProvisioner(context, tenantContext, Hasher, TimeProvider.System);

        var roles = await provisioner.EnsureSystemRolesAsync(CancellationToken.None);
        var user = await provisioner.AddUserAsync(email, password, "Test", email.Split('@')[0], null, roles[systemRole], isOwner, staffMemberId, CancellationToken.None);
        return new SeededUser(tenantId, user.Id, user.PublicId, user.Email, password);
    }

    /// <summary>A bookable person with no login, no services and no schedule.</summary>
    public async Task<long> CreateStaffMemberAsync(long tenantId, string firstName)
    {
        await using var context = CreateContext(tenantId);
        var staff = StaffMember.Create(new StaffDetails(firstName), DateTimeOffset.UtcNow);
        context.StaffMembers.Add(staff);
        await context.SaveChangesAsync();
        return staff.Id;
    }

    public async Task<string> CreateCustomRoleAsync(long tenantId, string name, string[] permissions)
    {
        await using var context = CreateContext(tenantId);
        var role = Role.CreateCustom(name, null, permissions, DateTimeOffset.UtcNow);
        context.Roles.Add(role);
        await context.SaveChangesAsync();
        return role.PublicId;
    }

    public async Task<SeededPlatformUser> CreatePlatformUserAsync(string email, string password, PlatformRole role)
    {
        await using var context = CreateContext(tenantId: null);
        var user = await new PlatformUserProvisioner(context, Hasher, TimeProvider.System)
            .CreateAsync(email, password, email.Split('@')[0], role, CancellationToken.None);
        return new SeededPlatformUser(user.Id, user.PublicId, user.Email, password);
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

public sealed record SeededUser(long TenantId, long Id, string PublicId, string Email, string Password);

public sealed record SeededPlatformUser(long Id, string PublicId, string Email, string Password);

[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerDatabaseFixture>
{
    public const string Name = "SQL Server";
}
