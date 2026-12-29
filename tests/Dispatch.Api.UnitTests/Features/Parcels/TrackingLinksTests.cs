using Microsoft.Extensions.Options;

namespace Dispatch.Api.UnitTests.Features.Parcels;

public sealed class TrackingLinksTests
{
    private static readonly TrackingLinks _links = Links("unit-test-key-for-tracking-links-0123456789");

    [Fact]
    public void A_link_key_matches_its_own_parcel_only()
    {
        var parcel = Guid.NewGuid();
        var key = _links.KeyFor(parcel);

        Assert.Equal(TrackingLinks.KeyLength, key.Length);
        Assert.True(_links.Matches(parcel, key));
        Assert.False(_links.Matches(Guid.NewGuid(), key));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void Wrong_keys_never_match(string? key) =>
        Assert.False(_links.Matches(Guid.NewGuid(), key));

    [Fact]
    public void Another_signing_key_gives_other_links()
    {
        var parcel = Guid.NewGuid();

        Assert.False(Links("another-unit-test-key-for-tracking-links-01").Matches(parcel, _links.KeyFor(parcel)));
    }

    [Fact]
    public void Keys_are_safe_in_a_url() =>
        Assert.All(Enumerable.Range(0, 200).Select(_ => _links.KeyFor(Guid.NewGuid())), key =>
            Assert.DoesNotContain(key, character => character is '+' or '/' or '='));

    private static TrackingLinks Links(string key) => new(Options.Create(new TrackingOptions { LinkKey = key }));
}
