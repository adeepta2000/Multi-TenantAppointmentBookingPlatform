using Slotly.Domain.Common;
using Slotly.Domain.Tenancy;

namespace Slotly.Domain.Tests.Tenancy;

public sealed class TenantDomainAndSettingTests
{
    [Theory]
    [InlineData("Booking.NadiaSalon.com.", "booking.nadiasalon.com")]
    [InlineData(" nadiasalon.com ", "nadiasalon.com")]
    [InlineData("bücher.example", "xn--bcher-kva.example")]
    public void Domains_are_normalised_to_lower_case_ASCII(string input, string expected) =>
        Assert.Equal(expected, TenantDomain.NormalizeHost(input));

    [Theory]
    [InlineData("localhost")]
    [InlineData("192.168.1.10")]
    [InlineData("-bad.example")]
    [InlineData("bad_host.example")]
    [InlineData("https://nadiasalon.com")]
    [InlineData("")]
    public void Invalid_domains_are_rejected(string input) =>
        Assert.Throws<DomainException>(() => TenantDomain.NormalizeHost(input));

    [Fact]
    public void A_new_domain_is_unverified_until_marked()
    {
        var domain = TenantDomain.Create("booking.nadiasalon.com", "token-123");
        Assert.False(domain.IsVerified);
        Assert.Equal(SslStatus.Pending, domain.SslStatus);

        var at = new DateTime(2026, 12, 11, 10, 0, 0, DateTimeKind.Utc);
        domain.MarkVerified(at);

        Assert.True(domain.IsVerified);
        Assert.Equal(at, domain.VerifiedAtUtc);
        Assert.Equal(SslStatus.Provisioning, domain.SslStatus);
    }

    [Theory]
    [InlineData("booking.leadTimeMinutes")]
    [InlineData("reminders:sms-enabled")]
    public void Valid_setting_keys_are_accepted(string key) =>
        Assert.Equal(key, TenantSetting.Create(key, "1", SettingDataType.Integer).Key);

    [Theory]
    [InlineData("")]
    [InlineData("1starts-with-digit")]
    [InlineData("has space")]
    public void Invalid_setting_keys_are_rejected(string key) =>
        Assert.Equal("setting.key", Assert.Throws<DomainException>(() => TenantSetting.Create(key, "x", SettingDataType.String)).Code);

    [Fact]
    public void Tenant_scoped_entities_never_set_their_own_TenantId() =>
        // TenantId is stamped by the persistence interceptor from the resolved tenant context.
        Assert.Equal(0, TenantSetting.Create("k", "v", SettingDataType.String).TenantId);
}
