namespace Dispatch.Api.UnitTests.Features.Fleet;

/// <summary>Which position reports are refused before they reach the database.</summary>
public sealed class PositionsTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 29, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(null, true)]
    [InlineData(0.0, true)]
    [InlineData(-9.0, true)]
    [InlineData(-11.0, false)]
    [InlineData(0.5, true)]
    [InlineData(2.0, false)]
    public void Reports_from_a_sane_clock_pass(double? minutesFromNow, bool passes)
    {
        var report = new PositionReport { Latitude = 52.37, Longitude = 4.89, RecordedAt = minutesFromNow is { } minutes ? _now.AddMinutes(minutes) : null };

        Assert.Equal(passes, Positions.Check(report, _now) is null);
    }
}
