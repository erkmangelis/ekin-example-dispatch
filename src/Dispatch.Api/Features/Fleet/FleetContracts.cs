using System.ComponentModel.DataAnnotations;

namespace Dispatch.Api.Features.Fleet;

/// <summary>Where the driver's phone is. Sent every few seconds while on shift.</summary>
public sealed record PositionReport
{
    [Range(-90, 90)]
    public double Latitude { get; init; }

    [Range(-180, 180)]
    public double Longitude { get; init; }

    /// <summary>Metres per second, when the phone knows.</summary>
    [Range(0, 100)]
    public double? Speed { get; init; }

    /// <summary>When the phone took the position. Later than now by more than a minute is refused; missing means now.</summary>
    public DateTimeOffset? RecordedAt { get; init; }
}

/// <param name="Stored">False when the report came too soon after the last one, or the driver is off shift.</param>
/// <param name="OnShift">Whether the driver is on shift.</param>
public sealed record PositionAck(bool Stored, bool OnShift);

public sealed record DriverResponse(
    Guid Id,
    string Name,
    string Vehicle,
    string? Phone,
    bool OnShift,
    DateTimeOffset? ShiftStartedAt,
    PointResponse? Position,
    DateTimeOffset? LastSeenAt,
    int OpenStops,
    bool Linked);

public sealed record NearbyDriverResponse(DriverResponse Driver, double DistanceMetres);

public sealed record TrailPoint(double Latitude, double Longitude, DateTimeOffset At);

public sealed record DepotResponse(Guid Id, string Name, string Address, PointResponse Location, string TimeZone);

/// <summary>Everything the dispatch board shows at once.</summary>
public sealed record BoardResponse(
    DepotResponse Depot,
    IReadOnlyList<ParcelResponse> Unassigned,
    IReadOnlyList<ParcelResponse> InProgress,
    IReadOnlyList<DriverResponse> Drivers);

/// <summary>A driver's day: who they are and their stops.</summary>
public sealed record DriverDayResponse(DriverResponse Driver, DepotResponse Depot, IReadOnlyList<ParcelResponse> Stops);

internal static class FleetViews
{
    public static DriverResponse ToResponse(Driver driver, int openStops) => new(
        driver.Id,
        driver.Name,
        driver.Vehicle.ToString(),
        driver.Phone,
        driver.OnShift,
        driver.ShiftStartedAt,
        driver.OnShift && driver.LastPosition is { } position ? ParcelViews.Point(position) : null,
        driver.LastSeenAt,
        openStops,
        driver.UserId is not null);

    public static DepotResponse ToResponse(Depot depot) => new(depot.Id, depot.Name, depot.Address, ParcelViews.Point(depot.Location), depot.TimeZone);
}

/// <param name="JobId">The background job that erases the trail.</param>
public sealed record EraseTrailResponse(string JobId);
