using System.Globalization;
using Slotly.Domain.Common;
using Slotly.Domain.Notifications;
using Slotly.Domain.Scheduling;
using Slotly.Domain.Tenancy;

namespace Slotly.Domain.Tests.Tenancy;

/// <summary>The starter configuration that makes "signup to a bookable page in five minutes" true (FR-1.1, §1.8).</summary>
public sealed class StarterKitTests
{
    private static readonly Weekend BangladeshWeekend = new(DayOfWeek.Friday, DayOfWeek.Saturday);
    private static readonly Weekend WesternWeekend = new(DayOfWeek.Sunday, DayOfWeek.Saturday);

    [Fact]
    public void A_salon_gets_haircut_colour_and_treatments_with_realistic_durations()
    {
        var kit = StarterKit.For(BusinessType.Salon);
        var byName = kit.Services.ToDictionary(s => s.Name);

        Assert.Equal(45, byName["Haircut"].DurationMinutes);
        Assert.Equal(120, byName["Hair colour"].DurationMinutes);
        Assert.Contains(kit.Services, s => s.Category == "Treatments");
        Assert.All(kit.Services, s => Assert.True(s.BufferAfterMinutes > 0, $"{s.Name} needs clean-up time"));
        Assert.Equal(BookingPageStyle.Warm, kit.Style);
    }

    [Fact]
    public void A_dental_clinic_gets_checkup_cleaning_and_filling()
    {
        var kit = StarterKit.For(BusinessType.Clinic);

        Assert.Equal(["Check-up", "Scale and polish", "Filling"], kit.Services.Select(s => s.Name));
        Assert.Equal([30, 45, 60], kit.Services.Select(s => s.DurationMinutes));
        Assert.Equal(BookingPageStyle.Clinical, kit.Style);
    }

    [Fact]
    public void A_tutor_gets_a_single_60_minute_session()
    {
        var service = Assert.Single(StarterKit.For(BusinessType.Tutor).Services);
        Assert.Equal(60, service.DurationMinutes);
    }

    [Theory]
    [InlineData(BusinessType.Salon)]
    [InlineData(BusinessType.Clinic)]
    [InlineData(BusinessType.Tutor)]
    [InlineData(BusinessType.Consultant)]
    [InlineData(BusinessType.Other)]
    public void Every_business_type_gets_valid_services_hours_and_policy(BusinessType type)
    {
        var kit = StarterKit.For(type);
        var now = DateTimeOffset.UtcNow;

        Assert.NotEmpty(kit.Services);
        foreach (var s in kit.Services)
        {
            // Every starter service passes the same validation as one typed in by the owner.
            _ = Service.Create(1, s.Name, s.Description, s.DurationMinutes, s.BufferBeforeMinutes, s.BufferAfterMinutes, s.PriceUsd, s.ColorHex, s.DeliveryMode, 0, now);
        }

        _ = BookingPolicy.CreateDefault(kit.Policy.MinLeadTimeMinutes, kit.Policy.MaxHorizonDays, kit.Policy.SlotGranularityMinutes, kit.Policy.FreeCancellationHours);

        foreach (var weekend in new[] { BangladeshWeekend, WesternWeekend })
        {
            var hours = kit.HoursFor(weekend);
            Assert.InRange(hours.Count, 4, 7);
            Assert.Equal(hours.Count, hours.Select(h => h.Day).Distinct().Count());
            Assert.All(hours, h => Assert.True(h.Close > h.Open));
            Assert.DoesNotContain(hours, h => h.Day == weekend.RestDay);

            // The longest service fits inside every open day: no day is unbookable by construction.
            var longest = kit.Services.Max(s => s.BufferBeforeMinutes + s.DurationMinutes + s.BufferAfterMinutes);
            Assert.All(hours, h => Assert.True((h.Close - h.Open).TotalMinutes >= longest, $"{type} {h.Day}"));

            var location = Location.Create("Main", "Asia/Dhaka", null, now);
            location.SetWeeklyHours(hours.Select(h => (h.Day, h.Open, h.Close)));
            Assert.Equal(7, location.Hours.Count);
        }
    }

    [Fact]
    public void A_salon_in_Bangladesh_closes_on_Friday_and_opens_on_Saturday()
    {
        var days = StarterKit.For(BusinessType.Salon).HoursFor(BangladeshWeekend).Select(h => h.Day).ToList();
        Assert.DoesNotContain(DayOfWeek.Friday, days);
        Assert.Contains(DayOfWeek.Saturday, days);
    }

    [Theory]
    [InlineData(35, "USD", 35)]
    [InlineData(35, "BDT", 4200)]
    [InlineData(90, "BDT", 10800)]
    [InlineData(35, "GBP", 30)]
    [InlineData(0, "BDT", 0)]
    [InlineData(35, "JPY", 0)] // unknown currency: "set your price", never dollars shown as yen
    public void Starter_prices_are_converted_and_rounded_to_real_price_points(decimal usd, string currency, decimal expected) =>
        Assert.Equal(expected, StarterPricing.Convert(usd, currency));

    [Fact]
    public void Region_defaults_use_valid_locales_and_currencies()
    {
        foreach (var zone in RegionDefaults.KnownZones.Append("Pacific/Auckland"))
        {
            var defaults = RegionDefaults.ForTimeZone(zone);
            Assert.Equal(zone, IanaTimeZone.Validate(zone));
            Assert.Equal(defaults.Locale, CultureInfo.GetCultureInfo(defaults.Locale, predefinedOnly: true).Name);
            Assert.True(StarterPricing.IsKnown(defaults.CurrencyCode), $"{zone}: {defaults.CurrencyCode}");
        }

        Assert.Equal(("BDT", "bn-BD"), (RegionDefaults.ForTimeZone("Asia/Dhaka").CurrencyCode, RegionDefaults.ForTimeZone("Asia/Dhaka").Locale));
    }

    [Fact]
    public void Default_notification_templates_are_valid_and_cover_the_enabled_settings()
    {
        var templates = DefaultNotificationTemplates.Templates
            .Select(t => NotificationTemplate.Create(t.EventKey, t.Channel, t.Subject, t.Body, t.WhatsAppTemplateName)).ToList();

        Assert.Equal(templates.Count, templates.Select(t => (t.EventKey, t.Channel)).Distinct().Count());
        Assert.All(templates.Where(t => t.Channel == NotificationChannel.WhatsApp), t =>
        {
            Assert.False(t.IsActive); // Meta must approve it first
            Assert.Equal(WhatsAppTemplateStatus.Draft, t.WhatsAppTemplateStatus);
        });

        foreach (var setting in DefaultNotificationTemplates.Settings)
        {
            Assert.Contains(templates, t => t.EventKey == setting.EventKey && t.Channel == setting.Channel);
        }

        Assert.Contains(DefaultNotificationTemplates.Settings, s => s is { EventKey: NotificationEvents.BookingConfirmed, Channel: NotificationChannel.Email, IsEnabled: true });
        Assert.Contains(DefaultNotificationTemplates.Settings, s => s is { EventKey: NotificationEvents.Reminder24h, IsEnabled: true, OffsetMinutes: -1440 });
    }

    [Theory]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0 }, false, "image/png")]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, false, "image/jpeg")]
    [InlineData(new byte[] { 0x00, 0x00, 0x01, 0x00, 0x01 }, true, "image/x-icon")]
    public void Branding_images_are_recognised_by_their_bytes(byte[] bytes, bool favicon, string contentType) =>
        Assert.Equal(contentType, BrandingImage.Validate(bytes, favicon).ContentType);

    [Fact]
    public void SVG_and_oversized_images_are_refused()
    {
        Assert.Equal("branding.image_type", Assert.Throws<DomainException>(() => BrandingImage.Validate("<svg onload=alert(1)>"u8, false)).Code);
        Assert.Equal("branding.image_type", Assert.Throws<DomainException>(() => BrandingImage.Validate([0x00, 0x00, 0x01, 0x00], isFavicon: false)).Code);
        Assert.Equal("branding.image_too_large", Assert.Throws<DomainException>(() => BrandingImage.Validate(new byte[BrandingImage.MaxFaviconBytes + 1], isFavicon: true)).Code);
    }
}
