namespace Dispatch.Api.UnitTests.Features.Parcels;

/// <summary>Which step may come next, for every status.</summary>
public sealed class ParcelRulesTests
{
    [Theory]
    [InlineData(nameof(ParcelStatus.Booked), true, false, false, false, true)]
    [InlineData(nameof(ParcelStatus.Assigned), true, true, true, false, true)]
    [InlineData(nameof(ParcelStatus.PickedUp), false, false, false, true, false)]
    [InlineData(nameof(ParcelStatus.Delivered), false, false, false, false, false)]
    [InlineData(nameof(ParcelStatus.Failed), false, false, false, false, false)]
    [InlineData(nameof(ParcelStatus.Cancelled), false, false, false, false, false)]
    public void Each_status_allows_only_its_next_steps(string name, bool assign, bool unassign, bool pickUp, bool close, bool cancel)
    {
        var status = Enum.Parse<ParcelStatus>(name);
        Assert.Equal(
            (assign, unassign, pickUp, close, cancel),
            (ParcelRules.CanAssign(status), ParcelRules.CanUnassign(status), ParcelRules.CanPickUp(status), ParcelRules.CanClose(status), ParcelRules.CanCancel(status)));
    }

    [Theory]
    [InlineData(nameof(ParcelStatus.Booked), true)]
    [InlineData(nameof(ParcelStatus.Assigned), true)]
    [InlineData(nameof(ParcelStatus.PickedUp), true)]
    [InlineData(nameof(ParcelStatus.Delivered), false)]
    [InlineData(nameof(ParcelStatus.Failed), false)]
    [InlineData(nameof(ParcelStatus.Cancelled), false)]
    public void Closed_parcels_are_never_open_again(string name, bool open) =>
        Assert.Equal(open, ParcelRules.IsOpen(Enum.Parse<ParcelStatus>(name)));

    [Fact]
    public void Only_a_parcel_on_its_way_shows_where_the_driver_is() =>
        Assert.Equal([ParcelStatus.PickedUp], Enum.GetValues<ParcelStatus>().Where(ParcelRules.ShowsDriver));

    [Fact]
    public void Tracking_codes_are_short_and_never_use_letters_people_misread()
    {
        var codes = Enumerable.Range(0, 500).Select(_ => TrackingCodes.NewCode()).ToList();

        Assert.All(codes, code =>
        {
            Assert.Equal(Parcel.CodeLength, code.Length);
            Assert.StartsWith("DSP-", code, StringComparison.Ordinal);
            Assert.DoesNotContain(code[4..], character => "01OIL".Contains(character, StringComparison.Ordinal));
        });
        Assert.Equal(codes.Count, codes.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData("DSP-4KX7QM", true)]
    [InlineData("DSP-4KX7Q", false)]
    [InlineData("DSP-4KX7Q0", false)]
    [InlineData("XYZ-4KX7QM", false)]
    [InlineData("DSP-4K:7QM", false)]
    public void Only_codes_from_the_alphabet_are_well_formed(string code, bool wellFormed) =>
        Assert.Equal(wellFormed, TrackingCodes.IsWellFormed(code));
}
