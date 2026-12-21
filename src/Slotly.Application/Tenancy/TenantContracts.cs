using Slotly.Domain.Tenancy;

namespace Slotly.Application.Tenancy;

/// <summary>
/// Self-serve signup (FR-1.1). Business name, email, phone and business type are the form; the time zone
/// comes from the browser (<c>Intl.DateTimeFormat().resolvedOptions().timeZone</c>). The owner's password
/// is chosen here because invitation-by-email arrives with notifications (phase 8). Everything optional
/// has a sensible default: the slug from the business name, currency and locale from the time zone.
/// </summary>
public sealed record SignupRequest(
    string? BusinessName,
    string? Email,
    string? Phone,
    BusinessType? BusinessType,
    string? Password,
    string? TimeZoneId,
    string? Slug = null,
    string? OwnerFirstName = null,
    string? OwnerLastName = null,
    string? CurrencyCode = null,
    string? Locale = null);

/// <summary>What provisioning created. Internal ids stay inside the API; the response uses public ids.</summary>
public sealed record ProvisionedTenant(
    long TenantId,
    string TenantPublicId,
    string Slug,
    string OwnerUserPublicId,
    string OwnerEmail,
    DateTime TrialEndsAtUtc,
    int ServiceCount);

public sealed record SlugAvailability(string Slug, bool Available, string? Reason);

/// <summary>FR-1.4 settings, plus the lifecycle facts the settings screen shows.</summary>
public sealed record TenantSettingsDto(
    string TimeZoneId,
    string CurrencyCode,
    string Locale,
    DayOfWeek WeekStartsOn,
    TimeFormat TimeFormat,
    DateFormat DateFormat,
    string Slug,
    bool SlugChangeable,
    DateTime SlugChangeableUntilUtc,
    TenantStatus Status,
    DateTime? TrialEndsAtUtc,
    DateTime? CancelledAtUtc,
    DateTime? DeletionAvailableFromUtc);

public sealed record UpdateTenantSettingsRequest(
    string? TimeZoneId,
    string? CurrencyCode,
    string? Locale,
    DayOfWeek? WeekStartsOn,
    TimeFormat? TimeFormat,
    DateFormat? DateFormat);

/// <summary>FR-1.5 branding. The foreground is derived from the accent by measured contrast, never configured.</summary>
public sealed record TenantBrandingDto(
    string AccentColorHex,
    string AccentForegroundHex,
    double AccentContrast,
    BookingPageStyle BookingPageStyle,
    bool HasLogo,
    bool HasFavicon,
    bool RemoveBranding);

public sealed record UpdateTenantBrandingRequest(string? AccentColorHex, BookingPageStyle? BookingPageStyle);

public sealed record ChangeSlugRequest(string? Slug);

public sealed record HardDeleteRequest(string? Confirmation);

public sealed record LifecycleChangeRequest(string? Reason);
