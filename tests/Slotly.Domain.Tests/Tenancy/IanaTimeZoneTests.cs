using Slotly.Domain.Common;

namespace Slotly.Domain.Tests.Tenancy;

public sealed class IanaTimeZoneTests
{
    [Theory]
    [InlineData("Asia/Dhaka")]
    [InlineData("Europe/London")]
    [InlineData("America/New_York")]
    [InlineData("UTC")]
    public void IANA_ids_are_accepted(string id) => Assert.Equal(id, IanaTimeZone.Validate(id));

    [Theory]
    [InlineData("Bangladesh Standard Time", "timezone.not_iana")]
    [InlineData("GMT Standard Time", "timezone.not_iana")]
    [InlineData("+06:00", "timezone.not_iana")]
    [InlineData("Mars/Olympus_Mons", "timezone.not_iana")]
    [InlineData("Etc/GMT-6", "timezone.fixed_offset")]
    [InlineData("", "timezone.required")]
    public void Windows_names_offsets_and_unknown_zones_are_rejected(string id, string code) =>
        Assert.Equal(code, Assert.Throws<DomainException>(() => IanaTimeZone.Validate(id)).Code);
}
