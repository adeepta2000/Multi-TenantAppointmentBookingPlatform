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

    public TimeFormat TimeFormat { get; private set; }
    public DateFormat DateFormat { get; private set; }

    public DateTime? SuspendedAtUtc { get; private set; }

    /// <summary>When the tenant cancelled. Hard deletion opens <see cref="TenantLifecycle.DeletionGracePeriod"/> later.</summary>
    public DateTime? CancelledAtUtc { get; private set; }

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
        DateTimeOffset nowUtc,
        BookingPageStyle bookingPageStyle = BookingPageStyle.Clean)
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

        if (!Enum.IsDefined(bookingPageStyle))
        {
            throw new DomainException("tenant.booking_page_style", "Unknown booking page style.");
        }

        var normalizedLocale = NormalizeLocale(locale);
        var (timeFormat, dateFormat) = FormatsFor(normalizedLocale);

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
            Locale = normalizedLocale,
            WeekStartsOn = RequireDay(weekStartsOn),
            TimeFormat = timeFormat,
            DateFormat = dateFormat,
            Status = TenantStatus.Trial,
            TrialEndsAtUtc = trialEndsAtUtc,
            PlanId = planId,
            AccentColorHex = DefaultAccentColorHex,
            BookingPageStyle = bookingPageStyle,
            RemoveBranding = false,
        };
    }

    // ------------------------------------------------------------------------------------------
    // Slug (FR-1.2): changeable for 7 days after signup, immutable afterwards.
    // ------------------------------------------------------------------------------------------

    /// <summary>FR-1.2: a slug may be changed for this long after the tenant was created, never after.</summary>
    public static readonly TimeSpan SlugChangeWindow = TimeSpan.FromDays(7);

    /// <summary>The last instant the slug may still change. Links and printed QR codes outlive the window.</summary>
    public DateTime SlugChangeableUntilUtc => CreatedAtUtc + SlugChangeWindow;

    public bool IsSlugChangeable(DateTime nowUtc) => nowUtc <= SlugChangeableUntilUtc;

    /// <summary>Changes the slug. Uniqueness is the caller's check, backed by the unique index.</summary>
    public void ChangeSlug(string newSlug, DateTime nowUtc)
    {
        EnsureNotDeleted();
        var slug = TenantSlug.Normalize(newSlug);
        if (slug == Slug)
        {
            return;
        }

        if (!IsSlugChangeable(nowUtc))
        {
            throw new DomainException(
                "slug.immutable",
                $"The booking address can only be changed in the first {SlugChangeWindow.Days} days after signup. " +
                $"'{Slug}' has been fixed since {SlugChangeableUntilUtc:yyyy-MM-dd HH:mm} UTC.");
        }

        Slug = slug;
    }

    // ------------------------------------------------------------------------------------------
    // Settings (FR-1.4) and branding (FR-1.5)
    // ------------------------------------------------------------------------------------------

    public void UpdateSettings(
        string timeZoneId,
        string currencyCode,
        string locale,
        DayOfWeek weekStartsOn,
        TimeFormat timeFormat,
        DateFormat dateFormat)
    {
        EnsureNotDeleted();
        if (!Enum.IsDefined(timeFormat))
        {
            throw new DomainException("tenant.time_format", "Unknown time format.");
        }

        if (!Enum.IsDefined(dateFormat))
        {
            throw new DomainException("tenant.date_format", "Unknown date format.");
        }

        TimeZoneId = IanaTimeZone.Validate(timeZoneId);
        CurrencyCode = NormalizeCurrency(currencyCode);
        Locale = NormalizeLocale(locale);
        WeekStartsOn = RequireDay(weekStartsOn);
        TimeFormat = timeFormat;
        DateFormat = dateFormat;
    }

    public void UpdateBranding(string accentColorHex, BookingPageStyle bookingPageStyle)
    {
        EnsureNotDeleted();
        if (!Enum.IsDefined(bookingPageStyle))
        {
            throw new DomainException("tenant.booking_page_style", "Unknown booking page style.");
        }

        ChangeAccentColor(accentColorHex);
        BookingPageStyle = bookingPageStyle;
    }

    /// <summary>Points the logo at a stored asset (or clears it). The path is chosen by the asset store, never by a client.</summary>
    public void SetLogoPath(string? path) => LogoPath = RequirePath(path);

    public void SetFaviconPath(string? path) => FaviconPath = RequirePath(path);

    // ------------------------------------------------------------------------------------------
    // Lifecycle (FR-1.6). Transition rules live in TenantLifecycle.
    // ------------------------------------------------------------------------------------------

    /// <summary>To <see cref="TenantStatus.Active"/>: a trial converted, a payment recovered, or a platform reinstatement.</summary>
    public void Activate()
    {
        MoveTo(TenantStatus.Active);
        SuspendedAtUtc = null;
        CancelledAtUtc = null;
    }

    /// <summary>A payment failed and the grace period has started (FR-2.5). The business keeps trading.</summary>
    public void MarkPastDue() => MoveTo(TenantStatus.PastDue);

    /// <summary>BR-13: the booking page closes and the dashboard becomes read-only. No data is touched.</summary>
    public void Suspend(DateTime nowUtc)
    {
        RequireUtc(nowUtc);
        MoveTo(TenantStatus.Suspended);
        SuspendedAtUtc = nowUtc;
    }

    /// <summary>The owner cancelled. Data is preserved and readable; hard deletion opens 30 days from now.</summary>
    public void Cancel(DateTime nowUtc)
    {
        RequireUtc(nowUtc);
        MoveTo(TenantStatus.Cancelled);
        CancelledAtUtc = nowUtc;
    }

    /// <summary>
    /// The owner changed their mind. Self-service reactivation returns a tenant to its trial while the
    /// trial is still running; after that, reactivating means paying, which is billing's job (phase 9).
    /// </summary>
    public void Reactivate(DateTime nowUtc)
    {
        if (Status != TenantStatus.Cancelled)
        {
            throw new DomainException("tenant.not_cancelled", "Only a cancelled business can be reactivated.");
        }

        if (TrialEndsAtUtc is not { } trialEnd || trialEnd <= nowUtc)
        {
            throw new DomainException(
                "tenant.reactivation_requires_plan",
                "The free trial has ended. Choose a plan to reactivate this business.");
        }

        MoveTo(TenantStatus.Trial);
        CancelledAtUtc = null;
        SuspendedAtUtc = null;
    }

    /// <summary>When hard deletion becomes possible, or null when the tenant is not cancelled.</summary>
    public DateTime? DeletionAvailableFromUtc => Status == TenantStatus.Cancelled ? CancelledAtUtc + TenantLifecycle.DeletionGracePeriod : null;

    /// <summary>The exact text the owner must type to confirm hard deletion. Deliberately not a checkbox.</summary>
    public string DeletionConfirmationPhrase => $"permanently delete {Slug}";

    /// <summary>
    /// FR-1.7: hard deletion is allowed only for a cancelled tenant, only once the grace period has passed,
    /// and only with the typed confirmation phrase, matched exactly.
    /// </summary>
    public void EnsureCanBeHardDeleted(DateTime nowUtc, string? typedConfirmation)
    {
        if (Status != TenantStatus.Cancelled || DeletionAvailableFromUtc is not { } availableFrom)
        {
            throw new DomainException("tenant.deletion_requires_cancellation", "Cancel the business first. It can be deleted 30 days after cancelling.");
        }

        if (nowUtc < availableFrom)
        {
            throw new DomainException(
                "tenant.deletion_too_early",
                $"This business can be permanently deleted from {availableFrom:yyyy-MM-dd HH:mm} UTC, 30 days after it was cancelled.");
        }

        if (!string.Equals(typedConfirmation?.Trim(), DeletionConfirmationPhrase, StringComparison.Ordinal))
        {
            throw new DomainException(
                "tenant.deletion_confirmation",
                $"Type '{DeletionConfirmationPhrase}' exactly to confirm. This cannot be undone.");
        }
    }

    /// <summary>
    /// Marks the tenant deleted and scrubs every personal detail from its row. The row itself is kept as a
    /// tombstone: platform audit history references it, and keeping the slug stops someone else claiming a
    /// former business's address and receiving its customers. Call only after the data has been purged.
    /// </summary>
    public void MarkHardDeleted(DateTime nowUtc, string? typedConfirmation)
    {
        EnsureCanBeHardDeleted(nowUtc, typedConfirmation);
        MoveTo(TenantStatus.Deleted);
        DeletedAtUtc = nowUtc;
        BusinessName = "Deleted business";
        OwnerEmail = $"deleted+{PublicId.ToLowerInvariant()}@deleted.slotly.invalid";
        OwnerPhone = null;
        LogoPath = null;
        FaviconPath = null;
        AccentColorHex = DefaultAccentColorHex;
    }

    private void MoveTo(TenantStatus target)
    {
        TenantLifecycle.EnsureCanTransition(Status, target);
        Status = target;
    }

    private void EnsureNotDeleted()
    {
        if (Status == TenantStatus.Deleted)
        {
            throw new DomainException("tenant.deleted", "This business has been deleted.");
        }
    }

    private static void RequireUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new DomainException("tenant.instant_utc", "Lifecycle instants must be UTC.");
        }
    }

    private static string? RequirePath(string? path) =>
        path is null ? null
        : path.Length is > 0 and <= 500 ? path
        : throw new DomainException("tenant.asset_path", "An asset path is 1-500 characters.");

    private static DayOfWeek RequireDay(DayOfWeek day) =>
        Enum.IsDefined(day) ? day : throw new DomainException("tenant.week_start", "Week start must be a day of the week.");

    /// <summary>Sensible display formats for a locale: what its own culture uses for times and dates.</summary>
    public static (TimeFormat Time, DateFormat Date) FormatsFor(string locale)
    {
        var format = CultureInfo.GetCultureInfo(locale).DateTimeFormat;
        var time = format.ShortTimePattern.Contains('H', StringComparison.Ordinal) ? TimeFormat.TwentyFourHour : TimeFormat.TwelveHour;
        var pattern = format.ShortDatePattern.ToLowerInvariant();
        var (d, m, y) = (pattern.IndexOf('d', StringComparison.Ordinal), pattern.IndexOf('m', StringComparison.Ordinal), pattern.IndexOf('y', StringComparison.Ordinal));
        var date = y >= 0 && y < m && y < d ? DateFormat.YearMonthDay
            : m >= 0 && m < d ? DateFormat.MonthDayYear
            : DateFormat.DayMonthYear;
        return (time, date);
    }

    /// <summary>Sets the accent colour, refusing any colour no button text could be read on (<see cref="AccentColor"/>).</summary>
    public void ChangeAccentColor(string hex) => AccentColorHex = AccentColor.Normalize(hex);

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

    [GeneratedRegex("^[A-Z]{3}$", RegexOptions.CultureInvariant)]
    private static partial Regex CurrencyCodeShape();
}
