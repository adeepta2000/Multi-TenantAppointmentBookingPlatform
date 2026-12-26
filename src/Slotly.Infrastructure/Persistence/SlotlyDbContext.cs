using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Domain.Billing;
using Slotly.Domain.Bookings;
using Slotly.Domain.Identity;
using Slotly.Domain.Notifications;
using Slotly.Domain.Platform;
using Slotly.Domain.Scheduling;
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

    // Tenant identity (tenant-scoped)
    public DbSet<TenantUser> TenantUsers => Set<TenantUser>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<TenantUserRole> TenantUserRoles => Set<TenantUserRole>();
    public DbSet<TenantInvitation> TenantInvitations => Set<TenantInvitation>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Permission> Permissions => Set<Permission>();

    // Scheduling configuration (tenant-scoped)
    public DbSet<Location> Locations => Set<Location>();
    public DbSet<BusinessHours> BusinessHours => Set<BusinessHours>();
    public DbSet<LocationHoliday> LocationHolidays => Set<LocationHoliday>();
    public DbSet<ServiceCategory> ServiceCategories => Set<ServiceCategory>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<ServiceLocation> ServiceLocations => Set<ServiceLocation>();
    public DbSet<ServiceVariant> ServiceVariants => Set<ServiceVariant>();
    public DbSet<ServiceResourceType> ServiceResourceTypes => Set<ServiceResourceType>();
    public DbSet<StaffMember> StaffMembers => Set<StaffMember>();
    public DbSet<StaffService> StaffServices => Set<StaffService>();
    public DbSet<StaffServiceVariant> StaffServiceVariants => Set<StaffServiceVariant>();
    public DbSet<StaffSchedule> StaffSchedules => Set<StaffSchedule>();
    public DbSet<StaffBreak> StaffBreaks => Set<StaffBreak>();
    public DbSet<StaffTimeOff> StaffTimeOff => Set<StaffTimeOff>();
    public DbSet<ResourceType> ResourceTypes => Set<ResourceType>();
    public DbSet<Resource> Resources => Set<Resource>();
    public DbSet<BookingPolicy> BookingPolicies => Set<BookingPolicy>();
    public DbSet<CustomField> CustomFields => Set<CustomField>();

    // Bookings and customers (tenant-scoped)
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<BookingResource> BookingResources => Set<BookingResource>();
    public DbSet<BookingStatusHistory> BookingStatusHistory => Set<BookingStatusHistory>();

    // Notifications (tenant-scoped)
    public DbSet<NotificationTemplate> NotificationTemplates => Set<NotificationTemplate>();
    public DbSet<NotificationSetting> NotificationSettings => Set<NotificationSetting>();

    // Platform (NOT tenant-scoped: Slotly's own staff and their audit trail)
    public DbSet<PlatformUser> PlatformUsers => Set<PlatformUser>();
    public DbSet<ImpersonationSession> ImpersonationSessions => Set<ImpersonationSession>();
    public DbSet<PlatformAuditLog> PlatformAuditLogs => Set<PlatformAuditLog>();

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
