namespace Dispatch.Api.Features.Fleet;

/// <summary>
/// Days as the depot lives them. Times are stored in UTC; "today" and a manifest's date are the
/// depot's local day, never the server's or the browser's.
/// </summary>
internal static class DepotClock
{
    public static TimeZoneInfo ZoneOf(Depot depot) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(depot.TimeZone, out var zone) ? zone : TimeZoneInfo.Utc;

    public static DateOnly Today(Depot depot, TimeProvider time) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), ZoneOf(depot)).DateTime);

    /// <summary>The UTC instants the local day starts and ends at (23 or 25 hours long when the clocks change).</summary>
    public static (DateTimeOffset From, DateTimeOffset Before) DayRange(Depot depot, DateOnly day)
    {
        var zone = ZoneOf(depot);
        return (Start(zone, day), Start(zone, day.AddDays(1)));
    }

    private static DateTimeOffset Start(TimeZoneInfo zone, DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        // Midnight can fall in a gap when clocks go forward; the day then starts at the first valid minute.
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }
}
