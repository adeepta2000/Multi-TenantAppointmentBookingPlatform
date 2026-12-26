using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Domain.Bookings;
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
        [typeof(LocationHoliday)] = "table: location_holidays",
        [typeof(ServiceCategory)] = "table: service_categories",
        [typeof(Service)] = "table: services",
        [typeof(ServiceLocation)] = "folded into services.location_ids",
        [typeof(ServiceVariant)] = "table: service_variants",
        [typeof(ServiceResourceType)] = "table: service_resource_types",
        [typeof(StaffMember)] = "table: staff",
        [typeof(StaffService)] = "table: staff_services (ids also folded into staff.service_ids)",
        [typeof(StaffServiceVariant)] = "folded into staff_services, one row per variant with its own terms",
        [typeof(StaffSchedule)] = "table: staff_schedules",
        [typeof(StaffBreak)] = "table: staff_breaks",
        [typeof(StaffTimeOff)] = "table: staff_time_off",
        [typeof(ResourceType)] = "table: resource_types",
        [typeof(Resource)] = "table: resources",
        [typeof(BookingPolicy)] = "table: booking_policies",
        [typeof(CustomField)] = "table: custom_fields",
        [typeof(Customer)] = "table: customers",
        [typeof(Booking)] = "table: bookings (never the manage token hash)",
        [typeof(BookingResource)] = "folded into bookings.resource_ids",
        [typeof(BookingStatusHistory)] = "table: booking_status_history",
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
        var services = await db.Services.AsNoTracking().Include(s => s.Locations).Include(s => s.Variants).Include(s => s.ResourceTypes).AsSplitQuery().OrderBy(s => s.DisplayOrder).ToListAsync(ct);
        var serviceIds = services.ToDictionary(s => s.Id, s => s.PublicId);
        var staff = await db.StaffMembers.AsNoTracking().Include(s => s.Services).ThenInclude(s => s.VariantOverrides).Include(s => s.Schedules).AsSplitQuery().OrderBy(s => s.DisplayOrder).ToListAsync(ct);
        var staffIds = staff.ToDictionary(s => s.Id, s => s.PublicId);
        var variantIds = services.SelectMany(s => s.Variants).ToDictionary(v => v.Id, v => v.PublicId);
        var resourceTypes = await db.ResourceTypes.AsNoTracking().OrderBy(t => t.Name).ToListAsync(ct);
        var resourceTypeIds = resourceTypes.ToDictionary(t => t.Id, t => t.PublicId);
        var roles = await db.Roles.AsNoTracking().Include(r => r.Permissions).OrderBy(r => r.Name).ToListAsync(ct);
        var roleNames = roles.ToDictionary(r => r.Id, r => r.Name);
        var users = await db.TenantUsers.AsNoTracking().Include(u => u.Roles).OrderBy(u => u.Email).ToListAsync(ct);
        var hours = await db.BusinessHours.AsNoTracking().OrderBy(h => h.LocationId).ThenBy(h => h.DayOfWeek).ToListAsync(ct);

        var resources = await db.Resources.AsNoTracking().OrderBy(r => r.Name).ToListAsync(ct);
        var resourceIds = resources.ToDictionary(r => r.Id, r => r.PublicId);
        var userIds = users.ToDictionary(u => u.Id, u => u.PublicId);
        var customers = await db.Customers.AsNoTracking().OrderBy(c => c.Id).ToListAsync(ct);
        var customerIds = customers.ToDictionary(c => c.Id, c => c.PublicId);
        var bookings = await db.Bookings.AsNoTracking().Include(b => b.Resources).Include(b => b.History).AsSplitQuery().OrderBy(b => b.Id).ToListAsync(ct);
        var bookingIds = bookings.ToDictionary(b => b.Id, b => b.PublicId);

        return
        [
            Table("settings", ["key", "value", "data_type"],
                (await db.TenantSettings.AsNoTracking().OrderBy(s => s.Key).ToListAsync(ct)).Select(s => Row(s.Key, s.Value, s.DataType.ToString()))),
            Table("custom_domains", ["domain", "is_verified", "verified_at_utc", "ssl_status"],
                (await db.TenantDomains.AsNoTracking().OrderBy(d => d.Domain).ToListAsync(ct)).Select(d => Row(d.Domain, d.IsVerified, d.VerifiedAtUtc, d.SslStatus.ToString()))),
            Table("locations", ["id", "name", "address_line1", "address_line2", "city", "phone", "time_zone", "latitude", "longitude", "is_active"],
                locations.Select(l => Row(l.PublicId, l.Name, l.AddressLine1, l.AddressLine2, l.City, l.Phone, l.TimeZoneId, l.Latitude, l.Longitude, l.IsActive))),
            Table("business_hours", ["location_id", "day_of_week", "open_time_local", "close_time_local", "is_closed"],
                hours.Select(h => Row(locationIds.GetValueOrDefault(h.LocationId), h.DayOfWeek.ToString(), Time(h.OpenTime), Time(h.CloseTime), h.IsClosed))),
            Table("location_holidays", ["location_id", "date", "name", "is_full_day", "start_time_local", "end_time_local"],
                (await db.LocationHolidays.AsNoTracking().OrderBy(h => h.HolidayDate).ToListAsync(ct)).Select(h =>
                    Row(locationIds.GetValueOrDefault(h.LocationId), Date(h.HolidayDate), h.Name, h.IsFullDay, Time(h.StartTime), Time(h.EndTime)))),
            Table("service_categories", ["name", "display_order", "is_active"],
                categories.Select(c => Row(c.Name, c.DisplayOrder, c.IsActive))),
            Table("services", ["id", "category", "name", "description", "duration_minutes", "buffer_before_minutes", "buffer_after_minutes",
                    "price", "deposit_type", "deposit_value", "capacity", "color", "delivery_mode", "is_bookable_online", "is_active", "location_ids"],
                services.Select(s => Row(s.PublicId, s.CategoryId is { } c ? categoryNames.GetValueOrDefault(c) : null, s.Name, s.Description,
                    s.DurationMinutes, s.BufferBeforeMinutes, s.BufferAfterMinutes, s.Price, s.DepositType.ToString(), s.DepositValue, s.Capacity,
                    s.ColorHex, s.DeliveryMode.ToString(), s.IsBookableOnline, s.IsActive,
                    string.Join(' ', s.Locations.Select(l => locationIds.GetValueOrDefault(l.LocationId)))))),
            Table("service_variants", ["id", "service_id", "name", "duration_minutes", "price", "is_active"],
                services.SelectMany(s => s.Variants.OrderBy(v => v.DisplayOrder).Select(v =>
                    Row(v.PublicId, s.PublicId, v.Name, v.DurationMinutes, v.Price, v.IsActive)))),
            Table("resource_types", ["id", "name", "is_active"], resourceTypes.Select(t => Row(t.PublicId, t.Name, t.IsActive))),
            Table("resources", ["id", "resource_type_id", "location_id", "name", "is_active"],
                resources.Select(r =>
                    Row(r.PublicId, resourceTypeIds.GetValueOrDefault(r.ResourceTypeId), locationIds.GetValueOrDefault(r.LocationId), r.Name, r.IsActive))),
            Table("service_resource_types", ["service_id", "resource_type_id", "quantity_required"],
                services.SelectMany(s => s.ResourceTypes.Select(r => Row(s.PublicId, resourceTypeIds.GetValueOrDefault(r.ResourceTypeId), r.QuantityRequired)))),
            Table("custom_fields", ["id", "service_id", "label", "field_type", "options_json", "is_required", "display_order"],
                (await db.CustomFields.AsNoTracking().OrderBy(f => f.ServiceId).ThenBy(f => f.DisplayOrder).ToListAsync(ct)).Select(f =>
                    Row(f.PublicId, f.ServiceId is { } s ? serviceIds.GetValueOrDefault(s) : null, f.Label, f.FieldType.ToString(), f.OptionsJson, f.IsRequired, f.DisplayOrder))),
            Table("staff", ["id", "first_name", "last_name", "display_name", "email", "phone", "bio", "primary_location_id", "is_bookable_online", "is_active", "service_ids"],
                staff.Select(s => Row(s.PublicId, s.FirstName, s.LastName, s.DisplayName, s.Email, s.Phone, s.Bio,
                    s.PrimaryLocationId is { } p ? locationIds.GetValueOrDefault(p) : null, s.IsBookableOnline, s.IsActive,
                    string.Join(' ', s.Services.Select(x => serviceIds.GetValueOrDefault(x.ServiceId)))))),
            Table("staff_schedules", ["staff_id", "location_id", "day_of_week", "start_time_local", "end_time_local", "effective_from", "effective_to", "is_active"],
                staff.SelectMany(s => s.Schedules.OrderBy(x => x.DayOfWeek).Select(x => Row(staffIds[s.Id], locationIds.GetValueOrDefault(x.LocationId),
                    x.DayOfWeek.ToString(), Time(x.StartTime), Time(x.EndTime), Date(x.EffectiveFrom), x.EffectiveTo is { } to ? Date(to) : null, x.IsActive)))),
            Table("staff_services", ["staff_id", "service_id", "variant_id", "duration_override_minutes", "price_override"],
                staff.SelectMany(s => s.Services.SelectMany(x =>
                    x.VariantOverrides.Select(v => Row(s.PublicId, serviceIds.GetValueOrDefault(x.ServiceId), variantIds.GetValueOrDefault(v.ServiceVariantId), v.DurationOverrideMinutes, v.PriceOverride))
                        .Prepend(Row(s.PublicId, serviceIds.GetValueOrDefault(x.ServiceId), null, x.DurationOverrideMinutes, x.PriceOverride))))),
            Table("staff_breaks", ["staff_id", "name", "day_of_week", "date", "start_time_local", "end_time_local"],
                (await db.StaffBreaks.AsNoTracking().OrderBy(b => b.StaffMemberId).ThenBy(b => b.DayOfWeek).ThenBy(b => b.SpecificDate).ToListAsync(ct)).Select(b =>
                    Row(staffIds.GetValueOrDefault(b.StaffMemberId), b.Name, b.DayOfWeek?.ToString(), b.SpecificDate is { } d ? Date(d) : null, Time(b.StartTime), Time(b.EndTime)))),
            Table("staff_time_off", ["staff_id", "start_local", "end_local", "is_all_day", "reason", "status", "notes"],
                (await db.StaffTimeOff.AsNoTracking().OrderBy(t => t.StartDateTimeLocal).ToListAsync(ct)).Select(t =>
                    Row(staffIds.GetValueOrDefault(t.StaffMemberId), LocalDateTime(t.StartDateTimeLocal), LocalDateTime(t.EndDateTimeLocal), t.IsAllDay, t.Reason, t.Status.ToString(), t.Notes))),
            Table("booking_policies", ["location_id", "min_lead_time_minutes", "max_horizon_days", "same_day_cutoff_local", "slot_granularity_minutes",
                    "slot_mode", "free_cancellation_hours", "late_cancellation_fee_type", "late_cancellation_fee_value", "no_show_fee", "allow_online_reschedule", "any_staff_strategy"],
                (await db.BookingPolicies.AsNoTracking().ToListAsync(ct)).Select(p => Row(p.LocationId is { } l ? locationIds.GetValueOrDefault(l) : null,
                    p.MinLeadTimeMinutes, p.MaxHorizonDays, Time(p.SameDayCutoffTime), p.SlotGranularityMinutes, p.SlotMode.ToString(), p.FreeCancellationHours,
                    p.LateCancellationFeeType.ToString(), p.LateCancellationFeeValue, p.NoShowFeeValue, p.AllowOnlineReschedule, p.AnyStaffStrategy.ToString()))),
            Table("customers", ["id", "first_name", "last_name", "phone", "email", "date_of_birth", "gender", "notes", "tags_json", "preferred_staff_id", "accepts_marketing",
                    "total_bookings", "completed_bookings", "no_show_count", "total_spent", "last_visit_at_utc", "is_blocked", "block_reason", "created_at_utc"],
                customers.Select(c => Row(c.PublicId, c.FirstName, c.LastName, c.Phone, c.Email, c.DateOfBirth is { } born ? Date(born) : null, c.Gender?.ToString(),
                    c.Notes, c.TagsJson, c.PreferredStaffId is { } p ? staffIds.GetValueOrDefault(p) : null, c.AcceptsMarketing, c.TotalBookings, c.CompletedBookings,
                    c.NoShowCount, c.TotalSpent, c.LastVisitAtUtc, c.IsBlocked, c.BlockReason, c.CreatedAtUtc))),
            Table("bookings", ["id", "reference", "status", "source", "location_id", "service_id", "variant_id", "staff_id", "customer_id", "resource_ids",
                    "start_utc", "end_utc", "start_local", "end_local", "duration_minutes", "buffer_before_minutes", "buffer_after_minutes", "service_name", "staff_name",
                    "price", "deposit_amount", "deposit_paid", "paid_amount", "free_cancellation_hours", "late_cancellation_fee_type", "late_cancellation_fee_value",
                    "no_show_fee", "customer_note", "staff_note", "custom_field_values_json", "cancellation_reason", "cancelled_by_user_id", "rescheduled_from_id", "created_at_utc"],
                bookings.Select(b => Row(b.PublicId, b.BookingReference, b.Status.ToString(), b.Source.ToString(), locationIds.GetValueOrDefault(b.LocationId),
                    serviceIds.GetValueOrDefault(b.ServiceId), b.ServiceVariantId is { } v ? variantIds.GetValueOrDefault(v) : null, staffIds.GetValueOrDefault(b.StaffMemberId),
                    customerIds.GetValueOrDefault(b.CustomerId), string.Join(' ', b.Resources.Select(r => resourceIds.GetValueOrDefault(r.ResourceId))),
                    b.StartUtc, b.EndUtc, LocalDateTime(b.StartLocal), LocalDateTime(b.EndLocal), b.DurationMinutes, b.BufferBeforeMinutes, b.BufferAfterMinutes,
                    b.ServiceNameSnapshot, b.StaffNameSnapshot, b.PriceSnapshot, b.DepositAmount, b.DepositPaid, b.PaidAmount, b.FreeCancellationHoursSnapshot,
                    b.LateCancellationFeeTypeSnapshot.ToString(), b.LateCancellationFeeValueSnapshot, b.NoShowFeeSnapshot, b.CustomerNote, b.StaffNote,
                    b.CustomFieldValuesJson, b.CancellationReason, b.CancelledById is { } by ? userIds.GetValueOrDefault(by) : null,
                    b.RescheduledFromBookingId is { } from ? bookingIds.GetValueOrDefault(from) : null, b.CreatedAtUtc))),
            Table("booking_status_history", ["booking_id", "from_status", "to_status", "reason", "changed_by_user_id", "changed_at_utc"],
                bookings.SelectMany(b => b.History.OrderBy(h => h.Id).Select(h => Row(b.PublicId, h.FromStatus?.ToString(), h.ToStatus.ToString(), h.Reason,
                    h.ChangedById is { } by ? userIds.GetValueOrDefault(by) : null, h.ChangedAtUtc)))),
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

    /// <summary>As text, with no trailing Z: a DateTime cell would be written as UTC, and this is wall-clock time (BR-05).</summary>
    private static string LocalDateTime(DateTime t) => t.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);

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
