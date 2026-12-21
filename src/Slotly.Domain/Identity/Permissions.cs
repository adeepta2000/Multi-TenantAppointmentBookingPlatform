namespace Slotly.Domain.Identity;

/// <summary>A permission in the platform-wide catalog. <see cref="Id"/> is stable and never reused.</summary>
public sealed record PermissionDefinition(long Id, string Key, string Description);

/// <summary>
/// The permission catalog. Permissions are defined in code and seeded into the Permissions table;
/// tenants compose them into their own roles (system roles plus any custom roles they define).
/// <para>
/// "*.view.own" permissions are the FR-9.6 scope for the Staff role: the holder sees only their own
/// calendar and their own customers' bookings. A role with the matching "*.view.all" permission sees
/// everything in the tenant. Ids are stable: append new permissions, never renumber or reuse.
/// </para>
/// </summary>
public static class Permissions
{
    public const string CalendarViewAll = "calendar.view.all";
    public const string CalendarViewOwn = "calendar.view.own";
    public const string BookingsViewAll = "bookings.view.all";
    public const string BookingsViewOwn = "bookings.view.own";
    public const string BookingsManage = "bookings.manage";
    public const string CustomersViewAll = "customers.view.all";
    public const string CustomersViewOwn = "customers.view.own";
    public const string CustomersManage = "customers.manage";
    public const string StaffManage = "staff.manage";
    public const string ServicesManage = "services.manage";
    public const string SettingsManage = "settings.manage";
    public const string ReportsView = "reports.view";
    public const string BillingManage = "billing.manage";
    public const string UsersView = "users.view";
    public const string UsersManage = "users.manage";
    public const string RolesManage = "roles.manage";

    public const int MaxKeyLength = 60;

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(1, CalendarViewAll, "See every staff member's calendar"),
        new(2, CalendarViewOwn, "See your own calendar"),
        new(3, BookingsViewAll, "See every booking's details"),
        new(4, BookingsViewOwn, "See the details of your own bookings"),
        new(5, BookingsManage, "Create, move and cancel bookings"),
        new(6, CustomersViewAll, "See every customer"),
        new(7, CustomersViewOwn, "See customers who booked with you"),
        new(8, CustomersManage, "Edit customers and their notes"),
        new(9, StaffManage, "Manage staff, schedules and time off"),
        new(10, ServicesManage, "Manage services and resources"),
        new(11, SettingsManage, "Manage business settings and branding"),
        new(12, ReportsView, "See reports"),
        new(13, BillingManage, "Manage the plan, billing and invoices"),
        new(14, UsersView, "See team members and roles"),
        new(15, UsersManage, "Invite and deactivate team members"),
        new(16, RolesManage, "Create and change roles"),
    ];

    private static readonly Dictionary<string, PermissionDefinition> ByKey = All.ToDictionary(p => p.Key, StringComparer.Ordinal);
    private static readonly Dictionary<long, PermissionDefinition> ById = All.ToDictionary(p => p.Id);

    public static bool IsKnown(string? key) => key is not null && ByKey.ContainsKey(key);

    public static PermissionDefinition Get(string key) =>
        ByKey.TryGetValue(key, out var definition)
            ? definition
            : throw new Common.DomainException("permission.unknown", $"'{key}' is not a known permission.");

    public static string KeyOf(long permissionId) =>
        ById.TryGetValue(permissionId, out var definition)
            ? definition.Key
            : throw new InvalidOperationException($"Permission id {permissionId} is not in the catalog.");
}

/// <summary>The roles every tenant starts with. System roles cannot be renamed, edited or deleted.</summary>
public static class SystemRoles
{
    public const string Owner = "Owner";
    public const string Admin = "Admin";
    public const string Manager = "Manager";
    public const string Staff = "Staff";

    public static IReadOnlyDictionary<string, IReadOnlyList<string>> PermissionsByRole { get; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            [Owner] = Permissions.All.Select(p => p.Key).ToList(),
            [Admin] = Permissions.All.Select(p => p.Key).Where(k => k != Permissions.BillingManage).ToList(),
            [Manager] =
            [
                Permissions.CalendarViewAll, Permissions.BookingsViewAll, Permissions.BookingsManage,
                Permissions.CustomersViewAll, Permissions.CustomersManage, Permissions.StaffManage,
                Permissions.ServicesManage, Permissions.ReportsView, Permissions.UsersView,
            ],

            // FR-9.6: the Staff role sees only its own calendar and its own customers' booking details.
            [Staff] = [Permissions.CalendarViewOwn, Permissions.BookingsViewOwn, Permissions.CustomersViewOwn],
        };

    public static bool IsSystemName(string name) =>
        PermissionsByRole.Keys.Any(k => string.Equals(k, name.Trim(), StringComparison.OrdinalIgnoreCase));
}
