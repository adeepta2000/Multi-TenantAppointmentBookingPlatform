using System.Globalization;
using System.Text.RegularExpressions;
using Slotly.Domain.Common;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Tenancy;

/// <summary>
/// A business using Slotly. This is the root of tenancy and therefore NOT an <see cref="ITenantEntity"/>:
/// it has no TenantId, its Id IS the tenant id. Persistence still filters it to the current tenant
/// (<c>Id == currentTenant</c>), so one tenant can never read another's row, including owner contact details.
/// </summary>
public sealed partial class Tenant : AuditableEntity
{
    public const string DefaultAccentColorHex = "#6D28D9";

    private Tenant()
    {
    }

    public string PublicId { get; private set; } = null!;
    public string Slug { get; private set; } = null!;
    public string BusinessName { get; private set; } = null!;
    public BusinessType BusinessType { get; private set; }
    public string OwnerEmail { get; private set; } = null!;
    public string? OwnerPhone { get; private set; }

    /// <summary>IANA id, e.g. <c>Asia/Dhaka</c>. Locations may override it.</summary>
    public string TimeZoneId { get; private set; } = null!;

    public string CurrencyCode { get; private set; } = null!;
    public string Locale { get; private set; } = null!;
    public DayOfWeek WeekStartsOn { get; private set; }
    public TenantStatus Status { get; private set; }
    public DateTime? TrialEndsAtUtc { get; private set; }
    public long PlanId { get; private set; }

    public string AccentColorHex { get; private set; } = DefaultAccentColorHex;
    public string? LogoPath { get; private set; }
    public string? FaviconPath { get; private set; }
    public BookingPageStyle BookingPageStyle { get; private set; }

    /// <summary>Plan-gated. Whether the plan allows it is checked by the application layer.</summary>
    public bool RemoveBranding { get; private set; }

    public DateTime? SuspendedAtUtc { get; private set; }
    public DateTime? DeletedAtUtc { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public static Tenant Create(
        string slug,
        string businessName,
        BusinessType businessType,
        string ownerEmail,
        string? ownerPhone,
        string timeZoneId,
        string currencyCode,
        string locale,
        DayOfWeek weekStartsOn,
        long planId,
        DateTime trialEndsAtUtc,
        DateTimeOffset nowUtc)
    {
        if (!Enum.IsDefined(businessType))
        {
            throw new DomainException("tenant.business_type", "Unknown business type.");
        }

        if (planId <= 0)
        {
            throw new DomainException("tenant.plan_required", "A tenant must be on a plan.");
        }

        if (trialEndsAtUtc.Kind != DateTimeKind.Utc)
        {
            throw new DomainException("tenant.trial_end_utc", "TrialEndsAtUtc must be a UTC instant.");
        }

        return new Tenant
        {
            PublicId = PublicIds.NewUlid(nowUtc),
            Slug = TenantSlug.Normalize(slug),
            BusinessName = RequireText(businessName, 200, "tenant.business_name", "Business name"),
            BusinessType = businessType,
            OwnerEmail = NormalizeEmail(ownerEmail),
            OwnerPhone = string.IsNullOrWhiteSpace(ownerPhone) ? null : RequireText(ownerPhone, 32, "tenant.owner_phone", "Owner phone"),
            TimeZoneId = IanaTimeZone.Validate(timeZoneId),
            CurrencyCode = NormalizeCurrency(currencyCode),
            Locale = NormalizeLocale(locale),
            WeekStartsOn = weekStartsOn,
            Status = TenantStatus.Trial,
            TrialEndsAtUtc = trialEndsAtUtc,
            PlanId = planId,
            AccentColorHex = DefaultAccentColorHex,
            BookingPageStyle = BookingPageStyle.Clean,
            RemoveBranding = false,
        };
    }

    public void ChangeAccentColor(string hex)
    {
        var value = hex?.Trim().ToUpperInvariant() ?? string.Empty;
        if (!HexColor().IsMatch(value))
        {
            throw new DomainException("tenant.accent_color", "Accent colour must be a #RRGGBB hex value.");
        }

        AccentColorHex = value;
    }

    public void Suspend(DateTime nowUtc)
    {
        if (Status is TenantStatus.Deleted)
        {
            throw new DomainException("tenant.deleted", "A deleted tenant cannot be suspended.");
        }

        Status = TenantStatus.Suspended;
        SuspendedAtUtc = nowUtc;
    }

    public void Activate()
    {
        if (Status is TenantStatus.Deleted)
        {
            throw new DomainException("tenant.deleted", "A deleted tenant cannot be activated.");
        }

        Status = TenantStatus.Active;
        SuspendedAtUtc = null;
    }

    private static string RequireText(string? value, int maxLength, string code, string label)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > maxLength)
        {
            throw new DomainException(code, $"{label} is required and at most {maxLength} characters.");
        }

        return trimmed;
    }

    private static string NormalizeEmail(string? email)
    {
        var value = RequireText(email, 256, "tenant.owner_email", "Owner email").ToLowerInvariant();
        var at = value.IndexOf('@', StringComparison.Ordinal);
        if (at <= 0 || at != value.LastIndexOf('@') || at == value.Length - 1)
        {
            throw new DomainException("tenant.owner_email", "Owner email is not a valid address.");
        }

        return value;
    }

    private static string NormalizeCurrency(string? code)
    {
        var value = code?.Trim().ToUpperInvariant() ?? string.Empty;
        if (!CurrencyCodeShape().IsMatch(value))
        {
            throw new DomainException("tenant.currency", "Currency must be a 3-letter ISO 4217 code.");
        }

        return value;
    }

    private static string NormalizeLocale(string? locale)
    {
        var value = locale?.Trim() ?? string.Empty;
        if (value.Length is 0 or > 10)
        {
            throw new DomainException("tenant.locale", "Locale must be a BCP 47 tag of at most 10 characters.");
        }

        try
        {
            return CultureInfo.GetCultureInfo(value, predefinedOnly: true).Name;
        }
        catch (CultureNotFoundException)
        {
            throw new DomainException("tenant.locale", $"'{value}' is not a known locale.");
        }
    }

    [GeneratedRegex("^#[0-9A-F]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColor();

    [GeneratedRegex("^[A-Z]{3}$", RegexOptions.CultureInvariant)]
    private static partial Regex CurrencyCodeShape();
}
