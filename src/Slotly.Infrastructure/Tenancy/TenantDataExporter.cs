using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Domain.Identity;
using Slotly.Domain.Notifications;
using Slotly.Domain.Scheduling;
using Slotly.Domain.Tenancy;
using Slotly.Domain.Throwaway;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Tenancy;

/// <summary>One exported table: column names and rows of plain values.</summary>
public sealed record ExportTable(string Name, IReadOnlyList<string> Columns, IReadOnlyList<object?[]> Rows);

/// <summary>
/// The tenant's data export (FR-1.7): a zip holding <c>data.json</c> (everything, one document) and one CSV
/// per table, for the business's own records or a move to another system.
/// <list type="bullet">
/// <item>Runs under the request's tenant: every query is under the tenant filter.</item>
/// <item>Public ids only. Internal keys never leave the API, so relationships are expressed with public ids
/// or names (a service lists its location ids; a user lists its role names).</item>
/// <item>No secrets: no password hashes, key hashes, refresh or invitation tokens.</item>
/// <item>CSV cells that a spreadsheet would run as a formula (<c>= + - @</c>) are neutralised, because every
/// text field is typed by someone else and the owner opens this file in Excel.</item>
/// </list>
/// <see cref="Coverage"/> states, for every tenant entity, how it is exported or why it is not; an
/// architecture test fails the build when a new tenant entity is missing from it.
/// </summary>
public sealed class TenantDataExporter(SlotlyDbContext db, ITenantContext tenantContext, TimeProvider clock)
{
    public const string FormatVersion = "slotly-tenant-export/v1";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Every tenant entity, and how the export treats it. Kept complete by an architecture test.</summary>
    public static IReadOnlyDictionary<Type, string> Coverage { get; } = new Dictionary<Type, string>
    {
        [typeof(TenantSetting)] = "table: settings",
        [typeof(TenantDomain)] = "table: custom_domains",
        [typeof(ApiKey)] = "table: api_keys (name, prefix and dates; never the key hash)",
        [typeof(Location)] = "table: locations",
        [typeof(BusinessHours)] = "table: business_hours",
        [typeof(ServiceCategory)] = "table: service_categories",
        [typeof(Service)] = "table: services",
        [typeof(ServiceLocation)] = "folded into services.location_ids",
        [typeof(StaffMember)] = "table: staff",
        [typeof(StaffService)] = "folded into staff.service_ids",
        [typeof(StaffSchedule)] = "table: staff_schedules",
        [typeof(BookingPolicy)] = "table: booking_policies",
        [typeof(NotificationTemplate)] = "table: notification_templates",
        [typeof(NotificationSetting)] = "table: notification_settings",
        [typeof(TenantUser)] = "table: users (never the password hash)",
        [typeof(TenantUserRole)] = "folded into users.roles",
        [typeof(Role)] = "table: roles",
        [typeof(RolePermission)] = "folded into roles.permissions",
        [typeof(TenantInvitation)] = "excluded: pending invitations are short-lived credentials, not business records",
        [typeof(RefreshToken)] = "excluded: sign-in session secrets",
        [typeof(ProbeCustomer)] = "excluded: phase-1 throwaway isolation probe, not business data",
        [typeof(ProbeNote)] = "excluded: phase-1 throwaway isolation probe, not business data",
    };

    /// <summary>Builds the export zip in memory. Fine at today's per-tenant volumes; becomes a background job with bookings.</summary>
    public async Task<(byte[] Zip, string FileName)> ExportAsync(CancellationToken ct)
    {
        _ = tenantContext.RequiredTenantId;
        var tenant = await db.Tenants.AsNoTracking().SingleAsync(ct);
        var tables = await BuildTablesAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;

        var business = new Dictionary<string, object?>
        {
            ["id"] = tenant.PublicId,
            ["slug"] = tenant.Slug,
            ["business_name"] = tenant.BusinessName,
            ["business_type"] = tenant.BusinessType.ToString(),
            ["owner_email"] = tenant.OwnerEmail,
            ["owner_phone"] = tenant.OwnerPhone,
            ["status"] = tenant.Status.ToString(),
            ["time_zone"] = tenant.TimeZoneId,
            ["currency"] = tenant.CurrencyCode,
            ["locale"] = tenant.Locale,
            ["week_starts_on"] = tenant.WeekStartsOn.ToString(),
            ["time_format"] = tenant.TimeFormat.ToString(),
            ["date_format"] = tenant.DateFormat.ToString(),
            ["accent_color"] = tenant.AccentColorHex,
            ["booking_page_style"] = tenant.BookingPageStyle.ToString(),
            ["trial_ends_at_utc"] = tenant.TrialEndsAtUtc,
            ["created_at_utc"] = tenant.CreatedAtUtc,
            ["cancelled_at_utc"] = tenant.CancelledAtUtc,
        };

        var document = new Dictionary<string, object?>
        {
            ["format"] = FormatVersion,
            ["exported_at_utc"] = now,
            ["business"] = business,
            ["tables"] = tables.ToDictionary(
                t => t.Name,
                t => t.Rows.Select(r => t.Columns.Select((c, i) => (c, r[i])).ToDictionary(x => x.c, x => x.Item2)).ToList()),
        };

        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            await WriteEntryAsync(zip, "data.json", JsonSerializer.SerializeToUtf8Bytes(document, Json), ct);
            await WriteEntryAsync(zip, "csv/business.csv", Csv(new ExportTable("business", [.. business.Keys], [[.. business.Values]])), ct);
            foreach (var table in tables)
            {
                await WriteEntryAsync(zip, $"csv/{table.Name}.csv", Csv(table), ct);
            }

            await WriteEntryAsync(zip, "README.txt", Encoding.UTF8.GetBytes(
                $"Slotly data export ({FormatVersion}) for {tenant.BusinessName} ({tenant.Slug}), {now:yyyy-MM-dd HH:mm} UTC.\n" +
                "data.json holds everything; csv/ holds one UTF-8 CSV per table. Times ending _utc are UTC; opening hours and\n" +
                "schedules are local wall-clock times in the location's time zone. Credentials and key secrets are never exported.\n"), ct);
        }

        return (buffer.ToArray(), $"slotly-export-{tenant.Slug}-{now:yyyyMMdd-HHmm}.zip");
    }

    public async Task<IReadOnlyList<ExportTable>> BuildTablesAsync(CancellationToken ct)
    {
        var locations = await db.Locations.AsNoTracking().OrderBy(l => l.DisplayOrder).ToListAsync(ct);
        var locationIds = locations.ToDictionary(l => l.Id, l => l.PublicId);
        var categories = await db.ServiceCategories.AsNoTracking().OrderBy(c => c.DisplayOrder).ToListAsync(ct);
        var categoryNames = categories.ToDictionary(c => c.Id, c => c.Name);
        var services = await db.Services.AsNoTracking().Include(s => s.Locations).OrderBy(s => s.DisplayOrder).ToListAsync(ct);
        var serviceIds = services.ToDictionary(s => s.Id, s => s.PublicId);
        var staff = await db.StaffMembers.AsNoTracking().Include(s => s.Services).Include(s => s.Schedules).OrderBy(s => s.DisplayOrder).ToListAsync(ct);
        var staffIds = staff.ToDictionary(s => s.Id, s => s.PublicId);
        var roles = await db.Roles.AsNoTracking().Include(r => r.Permissions).OrderBy(r => r.Name).ToListAsync(ct);
        var roleNames = roles.ToDictionary(r => r.Id, r => r.Name);
        var users = await db.TenantUsers.AsNoTracking().Include(u => u.Roles).OrderBy(u => u.Email).ToListAsync(ct);
        var hours = await db.BusinessHours.AsNoTracking().OrderBy(h => h.LocationId).ThenBy(h => h.DayOfWeek).ToListAsync(ct);

        return
        [
            Table("settings", ["key", "value", "data_type"],
                (await db.TenantSettings.AsNoTracking().OrderBy(s => s.Key).ToListAsync(ct)).Select(s => Row(s.Key, s.Value, s.DataType.ToString()))),
            Table("custom_domains", ["domain", "is_verified", "verified_at_utc", "ssl_status"],
                (await db.TenantDomains.AsNoTracking().OrderBy(d => d.Domain).ToListAsync(ct)).Select(d => Row(d.Domain, d.IsVerified, d.VerifiedAtUtc, d.SslStatus.ToString()))),
            Table("locations", ["id", "name", "address_line1", "address_line2", "city", "phone", "time_zone", "is_active"],
                locations.Select(l => Row(l.PublicId, l.Name, l.AddressLine1, l.AddressLine2, l.City, l.Phone, l.TimeZoneId, l.IsActive))),
            Table("business_hours", ["location_id", "day_of_week", "open_time_local", "close_time_local", "is_closed"],
                hours.Select(h => Row(locationIds.GetValueOrDefault(h.LocationId), h.DayOfWeek.ToString(), Time(h.OpenTime), Time(h.CloseTime), h.IsClosed))),
            Table("service_categories", ["name", "display_order", "is_active"],
                categories.Select(c => Row(c.Name, c.DisplayOrder, c.IsActive))),
            Table("services", ["id", "category", "name", "description", "duration_minutes", "buffer_before_minutes", "buffer_after_minutes",
                    "price", "deposit_type", "deposit_value", "capacity", "color", "delivery_mode", "is_bookable_online", "is_active", "location_ids"],
                services.Select(s => Row(s.PublicId, s.CategoryId is { } c ? categoryNames.GetValueOrDefault(c) : null, s.Name, s.Description,
                    s.DurationMinutes, s.BufferBeforeMinutes, s.BufferAfterMinutes, s.Price, s.DepositType.ToString(), s.DepositValue, s.Capacity,
                    s.ColorHex, s.DeliveryMode.ToString(), s.IsBookableOnline, s.IsActive,
                    string.Join(' ', s.Locations.Select(l => locationIds.GetValueOrDefault(l.LocationId)))))),
            Table("staff", ["id", "first_name", "last_name", "display_name", "email", "phone", "primary_location_id", "is_bookable_online", "is_active", "service_ids"],
                staff.Select(s => Row(s.PublicId, s.FirstName, s.LastName, s.DisplayName, s.Email, s.Phone,
                    s.PrimaryLocationId is { } p ? locationIds.GetValueOrDefault(p) : null, s.IsBookableOnline, s.IsActive,
                    string.Join(' ', s.Services.Select(x => serviceIds.GetValueOrDefault(x.ServiceId)))))),
            Table("staff_schedules", ["staff_id", "location_id", "day_of_week", "start_time_local", "end_time_local", "effective_from", "effective_to", "is_active"],
                staff.SelectMany(s => s.Schedules.OrderBy(x => x.DayOfWeek).Select(x => Row(staffIds[s.Id], locationIds.GetValueOrDefault(x.LocationId),
                    x.DayOfWeek.ToString(), Time(x.StartTime), Time(x.EndTime), Date(x.EffectiveFrom), x.EffectiveTo is { } to ? Date(to) : null, x.IsActive)))),
            Table("booking_policies", ["location_id", "min_lead_time_minutes", "max_horizon_days", "same_day_cutoff_local", "slot_granularity_minutes",
                    "slot_mode", "free_cancellation_hours", "late_cancellation_fee_type", "late_cancellation_fee_value", "no_show_fee", "allow_online_reschedule", "any_staff_strategy"],
                (await db.BookingPolicies.AsNoTracking().ToListAsync(ct)).Select(p => Row(p.LocationId is { } l ? locationIds.GetValueOrDefault(l) : null,
                    p.MinLeadTimeMinutes, p.MaxHorizonDays, Time(p.SameDayCutoffTime), p.SlotGranularityMinutes, p.SlotMode.ToString(), p.FreeCancellationHours,
                    p.LateCancellationFeeType.ToString(), p.LateCancellationFeeValue, p.NoShowFeeValue, p.AllowOnlineReschedule, p.AnyStaffStrategy.ToString()))),
            Table("notification_templates", ["event", "channel", "subject", "body", "whatsapp_template_name", "whatsapp_template_status", "is_active"],
                (await db.NotificationTemplates.AsNoTracking().OrderBy(t => t.EventKey).ThenBy(t => t.Channel).ToListAsync(ct)).Select(t =>
                    Row(t.EventKey, t.Channel.ToString(), t.Subject, t.Body, t.WhatsAppTemplateName, t.WhatsAppTemplateStatus?.ToString(), t.IsActive))),
            Table("notification_settings", ["event", "channel", "is_enabled", "offset_minutes"],
                (await db.NotificationSettings.AsNoTracking().OrderBy(s => s.EventKey).ThenBy(s => s.Channel).ToListAsync(ct)).Select(s =>
                    Row(s.EventKey, s.Channel.ToString(), s.IsEnabled, s.OffsetMinutes))),
            Table("roles", ["id", "name", "description", "is_system", "permissions"],
                roles.Select(r => Row(r.PublicId, r.Name, r.Description, r.IsSystem, string.Join(' ', r.PermissionKeys.Order(StringComparer.Ordinal))))),
            Table("users", ["id", "email", "first_name", "last_name", "phone", "is_owner", "is_active", "staff_id", "roles", "last_login_utc", "created_at_utc"],
                users.Select(u => Row(u.PublicId, u.Email, u.FirstName, u.LastName, u.Phone, u.IsOwner, u.IsActive,
                    u.StaffMemberId is { } s ? staffIds.GetValueOrDefault(s) : null,
                    string.Join(' ', u.Roles.Select(r => roleNames.GetValueOrDefault(r.RoleId))), u.LastLoginUtc, u.CreatedAtUtc))),
            Table("api_keys", ["id", "name", "key_prefix", "created_at_utc", "expires_at_utc", "revoked_at_utc"],
                (await db.ApiKeys.AsNoTracking().OrderBy(k => k.CreatedAtUtc).ToListAsync(ct)).Select(k =>
                    Row(k.PublicId, k.Name, k.KeyPrefix, k.CreatedAtUtc, k.ExpiresAtUtc, k.RevokedAtUtc))),
        ];
    }

    private static ExportTable Table(string name, string[] columns, IEnumerable<object?[]> rows) => new(name, columns, rows.ToList());

    private static object?[] Row(params object?[] values) => values;

    private static string? Time(TimeOnly? t) => t?.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static string Date(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>RFC 4180 CSV, UTF-8 with BOM (so Excel reads ৳ and Bangla correctly), formula-injection safe.</summary>
    public static byte[] Csv(ExportTable table)
    {
        var sb = new StringBuilder();
        sb.AppendJoin(',', table.Columns.Select(Cell)).Append("\r\n");
        foreach (var row in table.Rows)
        {
            sb.AppendJoin(',', row.Select(Cell)).Append("\r\n");
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    public static string Cell(object? value)
    {
        var text = value switch
        {
            null => string.Empty,
            DateTime dt => dt.ToString("yyyy-MM-ddTHH:mm:ss'Z'", CultureInfo.InvariantCulture),
            bool b => b ? "true" : "false",
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };

        // Formula injection: a cell starting with = + - @ (or a tab/CR) would run in a spreadsheet.
        if (text.Length > 0 && value is string && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            text = "'" + text;
        }

        return text.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;
    }

    private static async Task WriteEntryAsync(ZipArchive zip, string name, byte[] content, CancellationToken ct)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        await using var stream = entry.Open();
        await stream.WriteAsync(content, ct);
    }
}
