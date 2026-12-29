using Microsoft.Extensions.Time.Testing;
using NetTopologySuite.Geometries;

namespace Dispatch.Api.UnitTests.Features.Fleet;

/// <summary>"Today" and a day's range are the depot's, whatever zone the server runs in.</summary>
public sealed class DepotClockTests
{
    private static readonly Depot _amsterdam = new()
    {
        Name = "Amsterdam",
        Address = "Contactweg 40",
        Location = new Point(4.8566, 52.3866) { SRID = 4326 },
        TimeZone = "Europe/Amsterdam",
    };

    [Fact]
    public void Just_after_midnight_in_Amsterdam_is_already_the_next_day()
    {
        // 23:30 UTC on 1 July is 01:30 on 2 July in Amsterdam (UTC+2 in summer).
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 7, 1, 23, 30, 0, TimeSpan.Zero));

        Assert.Equal(new DateOnly(2026, 7, 2), DepotClock.Today(_amsterdam, time));
    }

    [Fact]
    public void A_day_starts_at_local_midnight()
    {
        var (from, before) = DepotClock.DayRange(_amsterdam, new DateOnly(2026, 1, 15));

        Assert.Equal(new DateTimeOffset(2026, 1, 14, 23, 0, 0, TimeSpan.Zero), from);
        Assert.Equal(TimeSpan.FromHours(24), before - from);
    }

    [Theory]
    [InlineData(2026, 3, 29, 23)]
    [InlineData(2026, 10, 25, 25)]
    public void The_days_the_clocks_change_are_23_or_25_hours_long(int year, int month, int day, int hours)
    {
        var (from, before) = DepotClock.DayRange(_amsterdam, new DateOnly(year, month, day));

        Assert.Equal(TimeSpan.FromHours(hours), before - from);
    }

    [Fact]
    public void An_unknown_zone_falls_back_to_UTC()
    {
        var depot = new Depot { Name = "Nowhere", Address = "-", Location = _amsterdam.Location, TimeZone = "Mars/Olympus" };

        Assert.Equal(TimeZoneInfo.Utc, DepotClock.ZoneOf(depot));
    }
}
