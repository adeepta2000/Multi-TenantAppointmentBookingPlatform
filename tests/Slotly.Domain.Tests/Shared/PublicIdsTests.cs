using Slotly.Shared.Ids;

namespace Slotly.Domain.Tests.Shared;

public sealed class PublicIdsTests
{
    [Fact]
    public void A_ULID_is_26_Crockford_base32_characters()
    {
        var id = PublicIds.NewUlid(new DateTimeOffset(2026, 12, 11, 0, 0, 0, TimeSpan.Zero));

        Assert.Equal(26, id.Length);
        Assert.True(PublicIds.IsValid(id));
        Assert.DoesNotContain(id, c => c is 'I' or 'L' or 'O' or 'U');
    }

    [Fact]
    public void ULIDs_sort_by_creation_time()
    {
        var earlier = PublicIds.NewUlid(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var later = PublicIds.NewUlid(new DateTimeOffset(2026, 1, 1, 0, 0, 1, TimeSpan.Zero));

        Assert.True(string.CompareOrdinal(earlier, later) < 0);
    }

    [Fact]
    public void ULIDs_are_unique_within_one_millisecond()
    {
        var now = DateTimeOffset.UnixEpoch.AddYears(56);
        var ids = Enumerable.Range(0, 10_000).Select(_ => PublicIds.NewUlid(now)).ToHashSet();

        Assert.Equal(10_000, ids.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FA")]
    [InlineData("01arz3ndektsv4rrffq69g5fav")]
    [InlineData("81ARZ3NDEKTSV4RRFFQ69G5FAV")]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FAI")]
    public void Malformed_ULIDs_are_invalid(string? value) => Assert.False(PublicIds.IsValid(value));
}
