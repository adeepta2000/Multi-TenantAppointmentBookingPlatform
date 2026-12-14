using Slotly.Domain.Common;
using Slotly.Domain.Tenancy;

namespace Slotly.Domain.Tests.Tenancy;

public sealed class TenantSlugTests
{
    [Theory]
    [InlineData("nadia", "nadia")]
    [InlineData("  Nadia-Salon ", "nadia-salon")]
    [InlineData("salon24", "salon24")]
    [InlineData("abc", "abc")]
    public void Valid_slugs_are_normalised(string input, string expected) =>
        Assert.Equal(expected, TenantSlug.Normalize(input));

    [Theory]
    [InlineData("www")]
    [InlineData("admin")]
    [InlineData("API")]
    [InlineData("app")]
    [InlineData("slotly")]
    [InlineData("slotly-support")]
    [InlineData("webhooks")]
    public void Reserved_words_are_blocked(string input) =>
        Assert.Equal("slug.reserved", Assert.Throws<DomainException>(() => TenantSlug.Normalize(input)).Code);

    [Theory]
    [InlineData("ab", "slug.length")]
    [InlineData("", "slug.length")]
    [InlineData(null, "slug.length")]
    [InlineData("-nadia", "slug.format")]
    [InlineData("nadia-", "slug.format")]
    [InlineData("nadia_salon", "slug.format")]
    [InlineData("nadia.salon", "slug.format")]
    [InlineData("nádia", "slug.format")]
    [InlineData("xn--nadia", "slug.format")]
    [InlineData("nadia--salon", "slug.format")]
    public void Malformed_slugs_are_rejected(string? input, string code) =>
        Assert.Equal(code, Assert.Throws<DomainException>(() => TenantSlug.Normalize(input)).Code);

    [Fact]
    public void Slugs_longer_than_60_characters_are_rejected() =>
        Assert.Equal("slug.length", Assert.Throws<DomainException>(() => TenantSlug.Normalize(new string('a', 61))).Code);
}
