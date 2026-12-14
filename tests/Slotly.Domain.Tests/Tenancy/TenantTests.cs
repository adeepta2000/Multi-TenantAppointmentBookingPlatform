using Slotly.Domain.Common;
using Slotly.Domain.Tenancy;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Tests.Tenancy;

public sealed class TenantTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_new_tenant_starts_on_trial_with_the_default_accent_and_a_ULID()
    {
        var tenant = Create();

        Assert.Equal(TenantStatus.Trial, tenant.Status);
        Assert.Equal("#6D28D9", tenant.AccentColorHex);
        Assert.Equal(BookingPageStyle.Clean, tenant.BookingPageStyle);
        Assert.False(tenant.RemoveBranding);
        Assert.True(PublicIds.IsValid(tenant.PublicId));
        Assert.Equal("nadia-salon", tenant.Slug);
        Assert.Equal("owner@nadia.example", tenant.OwnerEmail);
        Assert.Equal("BDT", tenant.CurrencyCode);
        Assert.Equal("bn-BD", tenant.Locale);
    }

    [Fact]
    public void The_tenant_root_is_not_itself_a_tenant_entity() =>
        // Its Id IS the tenant id; it is filtered by Id, not by a TenantId column.
        Assert.False(typeof(ITenantEntity).IsAssignableFrom(typeof(Tenant)));

    [Fact]
    public void A_Windows_time_zone_name_is_rejected() =>
        Assert.Equal("timezone.not_iana", Assert.Throws<DomainException>(() => Create(timeZone: "Bangladesh Standard Time")).Code);

    [Fact]
    public void A_reserved_slug_is_rejected() =>
        Assert.Equal("slug.reserved", Assert.Throws<DomainException>(() => Create(slug: "admin")).Code);

    [Theory]
    [InlineData("TK")]
    [InlineData("taka")]
    [InlineData("12$")]
    public void Currency_must_be_a_three_letter_code(string currency) =>
        Assert.Equal("tenant.currency", Assert.Throws<DomainException>(() => Create(currency: currency)).Code);

    [Fact]
    public void A_non_UTC_trial_end_is_rejected() =>
        Assert.Equal("tenant.trial_end_utc", Assert.Throws<DomainException>(() => Create(trialEnd: new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Unspecified))).Code);

    [Theory]
    [InlineData("#a3e635", "#A3E635")]
    [InlineData("#6D28D9", "#6D28D9")]
    public void Accent_colour_is_normalised(string input, string expected)
    {
        var tenant = Create();
        tenant.ChangeAccentColor(input);
        Assert.Equal(expected, tenant.AccentColorHex);
    }

    [Theory]
    [InlineData("6D28D9")]
    [InlineData("#6D28D")]
    [InlineData("#GGGGGG")]
    [InlineData("violet")]
    public void Malformed_accent_colours_are_rejected(string input) =>
        Assert.Equal("tenant.accent_color", Assert.Throws<DomainException>(() => Create().ChangeAccentColor(input)).Code);

    [Fact]
    public void Suspending_records_when_and_activating_clears_it()
    {
        var tenant = Create();
        var at = new DateTime(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);

        tenant.Suspend(at);
        Assert.Equal(TenantStatus.Suspended, tenant.Status);
        Assert.Equal(at, tenant.SuspendedAtUtc);

        tenant.Activate();
        Assert.Equal(TenantStatus.Active, tenant.Status);
        Assert.Null(tenant.SuspendedAtUtc);
    }

    private static Tenant Create(string slug = "Nadia-Salon", string timeZone = "Asia/Dhaka", string currency = "bdt", DateTime? trialEnd = null) =>
        Tenant.Create(
            slug, "Nadia Salon", BusinessType.Salon, "Owner@Nadia.example", "+8801711000001",
            timeZone, currency, "bn-BD", DayOfWeek.Saturday, planId: 1,
            trialEnd ?? new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc), Now);
}
