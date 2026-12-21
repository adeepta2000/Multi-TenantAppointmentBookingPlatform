using Slotly.Domain.Common;
using Slotly.Domain.Tenancy;

namespace Slotly.Domain.Tests.Tenancy;

/// <summary>FR-1.2 slug immutability, FR-1.4/1.5 settings and branding, FR-1.6 lifecycle, FR-1.7 deletion rules.</summary>
public sealed class TenantLifecycleTests
{
    private static readonly DateTime Created = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    // ------------------------------------------------------------------------------------------
    // Slug: changeable for 7 days, immutable afterwards (FR-1.2)
    // ------------------------------------------------------------------------------------------

    [Fact]
    public void Slug_can_change_within_seven_days_of_signup()
    {
        var tenant = Create();
        tenant.ChangeSlug("Nadia-Beauty", Created.AddDays(6).AddHours(23));
        Assert.Equal("nadia-beauty", tenant.Slug);
    }

    [Fact]
    public void Slug_change_after_seven_days_is_rejected()
    {
        var tenant = Create();

        var ex = Assert.Throws<DomainException>(() => tenant.ChangeSlug("nadia-beauty", Created.AddDays(7).AddSeconds(1)));

        Assert.Equal("slug.immutable", ex.Code);
        Assert.Equal("nadia-salon", tenant.Slug);
        Assert.False(tenant.IsSlugChangeable(Created.AddDays(8)));
        Assert.Equal(Created.AddDays(7), tenant.SlugChangeableUntilUtc);
    }

    [Fact]
    public void Changing_to_a_reserved_slug_is_rejected_even_inside_the_window() =>
        Assert.Equal("slug.reserved", Assert.Throws<DomainException>(() => Create().ChangeSlug("billing", Created.AddDays(1))).Code);

    [Fact]
    public void Setting_the_same_slug_after_the_window_is_a_no_op()
    {
        var tenant = Create();
        tenant.ChangeSlug("NADIA-SALON", Created.AddDays(30));
        Assert.Equal("nadia-salon", tenant.Slug);
    }

    [Theory]
    [InlineData("Nadia's Hair & Beauty", BusinessType.Salon, "nadias-hair-beauty")]
    [InlineData("Café Zoë", BusinessType.Other, "cafe-zoe")]
    [InlineData("  Dr. Rahman  Dental ", BusinessType.Clinic, "dr-rahman-dental")]
    [InlineData("নাদিয়া সেলুন", BusinessType.Salon, "salon")]
    [InlineData("A", BusinessType.Tutor, "tutor")]
    public void Slugs_are_suggested_from_the_business_name(string name, BusinessType type, string expected) =>
        Assert.Equal(expected, TenantSlug.Suggest(name, type));

    // ------------------------------------------------------------------------------------------
    // Lifecycle (FR-1.6)
    // ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(TenantStatus.Trial, TenantStatus.Active, true)]
    [InlineData(TenantStatus.Active, TenantStatus.PastDue, true)]
    [InlineData(TenantStatus.PastDue, TenantStatus.Suspended, true)]
    [InlineData(TenantStatus.Suspended, TenantStatus.Cancelled, true)]
    [InlineData(TenantStatus.Cancelled, TenantStatus.Deleted, true)]
    [InlineData(TenantStatus.Suspended, TenantStatus.Active, true)]
    [InlineData(TenantStatus.Trial, TenantStatus.Deleted, false)]
    [InlineData(TenantStatus.Active, TenantStatus.Deleted, false)]
    [InlineData(TenantStatus.Suspended, TenantStatus.Deleted, false)]
    [InlineData(TenantStatus.Deleted, TenantStatus.Active, false)]
    [InlineData(TenantStatus.Trial, TenantStatus.PastDue, false)]
    public void Lifecycle_transitions_follow_the_FR_1_6_order(TenantStatus from, TenantStatus to, bool allowed) =>
        Assert.Equal(allowed, TenantLifecycle.CanTransition(from, to));

    [Theory]
    [InlineData(TenantStatus.Trial, true, true)]
    [InlineData(TenantStatus.Active, true, true)]
    [InlineData(TenantStatus.PastDue, true, true)]
    [InlineData(TenantStatus.Suspended, false, false)]
    [InlineData(TenantStatus.Cancelled, false, false)]
    [InlineData(TenantStatus.Deleted, false, false)]
    public void Suspended_and_cancelled_tenants_take_no_bookings_and_no_dashboard_writes(TenantStatus status, bool bookings, bool writes)
    {
        Assert.Equal(bookings, TenantLifecycle.AcceptsPublicBookings(status));
        Assert.Equal(writes, TenantLifecycle.AllowsDashboardWrites(status));
    }

    [Theory]
    [InlineData(TenantStatus.Suspended)]
    [InlineData(TenantStatus.Cancelled)]
    public void Owner_reads_survive_suspension_and_cancellation(TenantStatus status) =>
        Assert.True(TenantLifecycle.AllowsOwnerReads(status));

    [Fact]
    public void Suspension_changes_status_only_and_keeps_every_detail()
    {
        var tenant = Create();
        tenant.UpdateBranding("#0F766E", BookingPageStyle.Warm);

        tenant.Suspend(Created.AddDays(20));

        Assert.Equal(TenantStatus.Suspended, tenant.Status);
        Assert.Equal(("Nadia Salon", "owner@nadia.example", "#0F766E", "nadia-salon"), (tenant.BusinessName, tenant.OwnerEmail, tenant.AccentColorHex, tenant.Slug));
    }

    [Fact]
    public void Reactivation_returns_a_cancelled_trial_to_its_trial()
    {
        var tenant = Create();
        tenant.Cancel(Created.AddDays(3));

        tenant.Reactivate(Created.AddDays(4));

        Assert.Equal(TenantStatus.Trial, tenant.Status);
        Assert.Null(tenant.CancelledAtUtc);
    }

    [Fact]
    public void Reactivation_after_the_trial_needs_a_plan()
    {
        var tenant = Create();
        tenant.Cancel(Created.AddDays(3));
        Assert.Equal("tenant.reactivation_requires_plan", Assert.Throws<DomainException>(() => tenant.Reactivate(Created.AddDays(15))).Code);
    }

    // ------------------------------------------------------------------------------------------
    // Hard deletion (FR-1.7): cancelled, 30 days later, typed confirmation
    // ------------------------------------------------------------------------------------------

    [Fact]
    public void Hard_deletion_requires_cancellation_first() =>
        Assert.Equal("tenant.deletion_requires_cancellation",
            Assert.Throws<DomainException>(() => Create().EnsureCanBeHardDeleted(Created.AddDays(90), "permanently delete nadia-salon")).Code);

    [Fact]
    public void Hard_deletion_is_refused_before_thirty_days_after_cancellation()
    {
        var tenant = Create();
        tenant.Cancel(Created.AddDays(1));

        var ex = Assert.Throws<DomainException>(() => tenant.EnsureCanBeHardDeleted(Created.AddDays(30).AddHours(23), "permanently delete nadia-salon"));

        Assert.Equal("tenant.deletion_too_early", ex.Code);
        Assert.Equal(Created.AddDays(31), tenant.DeletionAvailableFromUtc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("yes")]
    [InlineData("delete nadia-salon")]
    [InlineData("PERMANENTLY DELETE NADIA-SALON")]
    [InlineData("permanently delete london-physio")]
    public void Hard_deletion_requires_the_exact_typed_confirmation(string? typed)
    {
        var tenant = Create();
        tenant.Cancel(Created.AddDays(1));
        Assert.Equal("tenant.deletion_confirmation", Assert.Throws<DomainException>(() => tenant.EnsureCanBeHardDeleted(Created.AddDays(40), typed)).Code);
    }

    [Fact]
    public void Hard_deletion_scrubs_personal_details_and_keeps_the_slug_as_a_tombstone()
    {
        var tenant = Create();
        tenant.Cancel(Created.AddDays(1));

        tenant.MarkHardDeleted(Created.AddDays(31), "permanently delete nadia-salon");

        Assert.Equal(TenantStatus.Deleted, tenant.Status);
        Assert.Equal(Created.AddDays(31), tenant.DeletedAtUtc);
        Assert.Equal("Deleted business", tenant.BusinessName);
        Assert.DoesNotContain("nadia.example", tenant.OwnerEmail, StringComparison.Ordinal);
        Assert.Null(tenant.OwnerPhone);
        Assert.Equal("nadia-salon", tenant.Slug);
        Assert.Throws<DomainException>(() => tenant.Activate());
    }

    // ------------------------------------------------------------------------------------------
    // Settings (FR-1.4) and branding (FR-1.5)
    // ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("en-US", TimeFormat.TwelveHour, DateFormat.MonthDayYear)]
    [InlineData("en-GB", TimeFormat.TwentyFourHour, DateFormat.DayMonthYear)]
    [InlineData("de-DE", TimeFormat.TwentyFourHour, DateFormat.DayMonthYear)]
    public void Time_and_date_formats_default_from_the_locale(string locale, TimeFormat time, DateFormat date) =>
        Assert.Equal((time, date), Tenant.FormatsFor(locale));

    [Fact]
    public void Settings_update_validates_every_field()
    {
        var tenant = Create();
        tenant.UpdateSettings("Europe/London", "gbp", "en-GB", DayOfWeek.Monday, TimeFormat.TwentyFourHour, DateFormat.YearMonthDay);

        Assert.Equal(("Europe/London", "GBP", "en-GB", DayOfWeek.Monday, TimeFormat.TwentyFourHour, DateFormat.YearMonthDay),
            (tenant.TimeZoneId, tenant.CurrencyCode, tenant.Locale, tenant.WeekStartsOn, tenant.TimeFormat, tenant.DateFormat));
        Assert.Equal("timezone.not_iana", Assert.Throws<DomainException>(() =>
            tenant.UpdateSettings("GMT Standard Time", "GBP", "en-GB", DayOfWeek.Monday, TimeFormat.TwentyFourHour, DateFormat.YearMonthDay)).Code);
        Assert.Equal("tenant.week_start", Assert.Throws<DomainException>(() =>
            tenant.UpdateSettings("Europe/London", "GBP", "en-GB", (DayOfWeek)9, TimeFormat.TwentyFourHour, DateFormat.YearMonthDay)).Code);
    }

    [Theory]
    [InlineData("#6D28D9", "#FFFFFF")] // default violet: white text
    [InlineData("#A3E635", "#18181B")] // electric lime: near-black text
    [InlineData("#FDE047", "#18181B")] // bright yellow
    [InlineData("#1E1036", "#FFFFFF")] // grape ink
    public void The_button_foreground_is_chosen_by_measured_contrast(string accent, string expected)
    {
        var (foreground, contrast) = AccentColor.Foreground(accent);
        Assert.Equal(expected, foreground);
        Assert.True(contrast >= AccentColor.MinimumContrast, $"{accent} on {foreground}: {contrast:0.00}:1");
    }

    [Theory]
    [InlineData("#808080")]
    [InlineData("#E04040")]
    public void An_accent_no_button_text_can_be_read_on_is_refused(string accent) =>
        Assert.Equal("tenant.accent_contrast", Assert.Throws<DomainException>(() => Create().ChangeAccentColor(accent)).Code);

    [Fact]
    public void Every_accepted_accent_has_a_foreground_of_at_least_4_5_to_1()
    {
        // Sweep the grey axis and a hue wheel: whatever is accepted is readable.
        for (var v = 0; v <= 255; v += 5)
        {
            foreach (var hex in new[] { $"#{v:X2}{v:X2}{v:X2}", $"#{v:X2}2899", $"#22{v:X2}88", $"#E6{v:X2}10" })
            {
                try
                {
                    var accepted = AccentColor.Normalize(hex);
                    Assert.True(AccentColor.Foreground(accepted).Contrast >= 4.5, hex);
                }
                catch (DomainException ex) when (ex.Code == "tenant.accent_contrast")
                {
                    // refused, as it should be
                }
            }
        }
    }

    private static Tenant Create()
    {
        var tenant = Tenant.Create(
            "nadia-salon", "Nadia Salon", BusinessType.Salon, "owner@nadia.example", "+8801711000001",
            "Asia/Dhaka", "BDT", "bn-BD", DayOfWeek.Saturday, planId: 1, Created.AddDays(14), Created);
        ((IAuditable)tenant).StampCreated(Created, null);
        return tenant;
    }
}
