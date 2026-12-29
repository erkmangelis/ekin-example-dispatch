using Microsoft.EntityFrameworkCore;
using NetTopologySuite;
using NetTopologySuite.Geometries;

namespace Dispatch.Modules.Fleet;

/// <summary>A driver near a point, for the dispatcher's suggestion list.</summary>
internal sealed record NearbyDriver(Driver Driver, double DistanceMetres, int OpenStops);

/// <summary>A driver on the board, with how many parcels they still have.</summary>
internal sealed record DriverOnBoard(Driver Driver, int OpenStops);

/// <summary>What a position report did.</summary>
internal enum PositionResult
{
    Stored,

    /// <summary>Too soon after the last one, or older than it: nothing written.</summary>
    Ignored,

    /// <summary>The driver is not on shift, so the position is not kept.</summary>
    OffShift,
}

/// <summary>Reads and writes of the fleet's tables. Every rule about drivers lives here or in the host's FleetService.</summary>
internal sealed class FleetStore(IFleetDbContext db)
{
    private static readonly GeometryFactory _geometry = NtsGeometryServices.Instance.CreateGeometryFactory(FleetSchema.Srid);

    /// <summary>A point from latitude and longitude. Points are longitude (X) then latitude (Y).</summary>
    public static Point PointAt(double latitude, double longitude) => _geometry.CreatePoint(new Coordinate(longitude, latitude));

    public Task<Depot?> FindDepotAsync(Guid id, CancellationToken cancellationToken) =>
        db.Depots.AsNoTracking().FirstOrDefaultAsync(depot => depot.Id == id, cancellationToken);

    public Task<List<Depot>> ListDepotsAsync(CancellationToken cancellationToken) =>
        db.Depots.AsNoTracking().OrderBy(depot => depot.Name).ToListAsync(cancellationToken);

    /// <summary>The active dispatcher row of an account, linking it by verified email on the first sign-in.</summary>
    public async Task<Dispatcher?> DispatcherForAsync(string userId, string? verifiedEmail, CancellationToken cancellationToken) =>
        await LinkAsync(db.Dispatchers, userId, verifiedEmail, cancellationToken);

    /// <summary>The active driver row of an account, linking it by verified email on the first sign-in.</summary>
    public async Task<Driver?> DriverForAsync(string userId, string? verifiedEmail, CancellationToken cancellationToken) =>
        await LinkAsync(db.Drivers, userId, verifiedEmail, cancellationToken);

    public Task<Driver?> FindDriverAsync(Guid id, CancellationToken cancellationToken) =>
        db.Drivers.AsNoTracking().FirstOrDefaultAsync(driver => driver.Id == id, cancellationToken);

    /// <summary>The user ids of a depot's linked, active dispatchers: who hears about trouble.</summary>
    public Task<List<string>> DispatcherUserIdsAsync(Guid depotId, CancellationToken cancellationToken) =>
        db.Dispatchers.AsNoTracking()
            .Where(dispatcher => dispatcher.DepotId == depotId && dispatcher.Active && dispatcher.UserId != null)
            .Select(dispatcher => dispatcher.UserId!)
            .ToListAsync(cancellationToken);

    public async Task<List<DriverOnBoard>> DriversOfAsync(Guid depotId, CancellationToken cancellationToken)
    {
        var rows = await db.Drivers.AsNoTracking()
            .Where(driver => driver.DepotId == depotId && driver.Active)
            .OrderBy(driver => driver.Name)
            .Select(driver => new { Driver = driver, Stops = db.DriverStops.Count(stop => stop.DriverId == driver.Id) })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => new DriverOnBoard(row.Driver, row.Stops))];
    }

    /// <summary>
    /// Active drivers of the depot on shift whose phone reported in the last <paramref name="freshFor"/>,
    /// nearest to <paramref name="point"/> first, with their open stops.
    /// </summary>
    public async Task<List<NearbyDriver>> NearestAsync(Guid depotId, Point point, DateTimeOffset now, TimeSpan freshFor, int limit, CancellationToken cancellationToken)
    {
        var since = now - freshFor;
        var rows = await db.Drivers.AsNoTracking()
            .Where(driver => driver.DepotId == depotId && driver.Active && driver.OnShift && driver.LastPosition != null && driver.LastSeenAt >= since)
            // On geography, Distance is metres along the earth, and the GiST index orders by it.
            .OrderBy(driver => driver.LastPosition!.Distance(point))
            .Take(limit)
            .Select(driver => new
            {
                Driver = driver,
                Distance = driver.LastPosition!.Distance(point),
                Stops = db.DriverStops.Count(stop => stop.DriverId == driver.Id),
            })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => new NearbyDriver(row.Driver, row.Distance, row.Stops))];
    }

    /// <summary>
    /// Keeps a position. The hot path: one conditional UPDATE without loading the driver, and a trail
    /// point only when the driver moved or some time passed.
    /// </summary>
    public async Task<PositionResult> ReportPositionAsync(Guid driverId, Point point, DateTimeOffset at, double? speed, CancellationToken cancellationToken)
    {
        var notBefore = at - FleetLimits.MinReportInterval;
        var updated = await db.Drivers
            .Where(driver => driver.Id == driverId && driver.OnShift && (driver.LastSeenAt == null || driver.LastSeenAt <= notBefore))
            .ExecuteUpdateAsync(
                set => set.SetProperty(driver => driver.LastPosition, point)
                    .SetProperty(driver => driver.LastSeenAt, at)
                    .SetProperty(driver => driver.LastSpeed, speed),
                cancellationToken);
        if (updated == 0)
        {
            var onShift = await db.Drivers.AnyAsync(driver => driver.Id == driverId && driver.OnShift, cancellationToken);
            return onShift ? PositionResult.Ignored : PositionResult.OffShift;
        }

        var last = await db.DriverPositions.AsNoTracking()
            .Where(position => position.DriverId == driverId)
            .OrderByDescending(position => position.At)
            .Select(position => new { position.At, Metres = position.Location.Distance(point) })
            .FirstOrDefaultAsync(cancellationToken);
        if (last is null || at - last.At >= FleetLimits.TrailEvery || last.Metres >= FleetLimits.TrailMetres)
        {
            db.DriverPositions.Add(new DriverPosition { DriverId = driverId, At = at, Location = point });
            await db.SaveChangesAsync(cancellationToken);
        }

        return PositionResult.Stored;
    }

    /// <summary>The driver's trail since <paramref name="since"/>, oldest first.</summary>
    public Task<List<DriverPosition>> TrailAsync(Guid driverId, DateTimeOffset since, int limit, CancellationToken cancellationToken) =>
        db.DriverPositions.AsNoTracking()
            .Where(position => position.DriverId == driverId && position.At >= since)
            .OrderByDescending(position => position.At)
            .Take(limit)
            .OrderBy(position => position.At)
            .ToListAsync(cancellationToken);

    /// <summary>Starts or ends a shift. Returns false when it already was in that state.</summary>
    public async Task<bool> SetShiftAsync(Driver driver, bool onShift, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var stored = await db.Drivers.SingleAsync(row => row.Id == driver.Id, cancellationToken);
        if (stored.OnShift == onShift)
        {
            return false;
        }

        stored.OnShift = onShift;
        stored.ShiftStartedAt = onShift ? now : null;
        if (!onShift)
        {
            // Off shift, nobody may see where the driver is.
            stored.LastPosition = null;
            stored.LastSpeed = null;
        }

        await db.SaveChangesAsync(cancellationToken);
        driver.OnShift = stored.OnShift;
        driver.ShiftStartedAt = stored.ShiftStartedAt;
        driver.LastPosition = stored.LastPosition;
        return true;
    }

    /// <summary>Drivers on shift whose phone has been silent since <paramref name="silentSince"/>.</summary>
    public Task<List<Driver>> SilentOnShiftAsync(DateTimeOffset silentSince, CancellationToken cancellationToken) =>
        db.Drivers.AsNoTracking()
            .Where(driver => driver.OnShift && (driver.LastSeenAt == null ? driver.ShiftStartedAt < silentSince : driver.LastSeenAt < silentSince))
            .ToListAsync(cancellationToken);

    public Task<int> OpenStopsAsync(Guid driverId, CancellationToken cancellationToken) =>
        db.DriverStops.CountAsync(stop => stop.DriverId == driverId, cancellationToken);

    /// <summary>The parcel is now the driver's. Safe to repeat; a parcel with another driver moves.</summary>
    public async Task AddStopAsync(Guid driverId, Guid parcelId, DateTimeOffset assignedAt, CancellationToken cancellationToken)
    {
        await db.DriverStops.Where(stop => stop.ParcelId == parcelId && stop.DriverId != driverId).ExecuteDeleteAsync(cancellationToken);
        if (await db.DriverStops.AnyAsync(stop => stop.ParcelId == parcelId, cancellationToken)
            || !await db.Drivers.AnyAsync(driver => driver.Id == driverId, cancellationToken))
        {
            return;
        }

        db.DriverStops.Add(new DriverStop { DriverId = driverId, ParcelId = parcelId, AssignedAt = assignedAt });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Another delivery of the same event added it first.
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>The parcel is no longer any driver's. Safe to repeat.</summary>
    public Task RemoveStopAsync(Guid parcelId, CancellationToken cancellationToken) =>
        db.DriverStops.Where(stop => stop.ParcelId == parcelId).ExecuteDeleteAsync(cancellationToken);

    /// <summary>Drops trail points older than <paramref name="before"/>. A bulk delete: nothing else ever changes them.</summary>
    public Task<int> EraseTrailAsync(Guid driverId, DateTimeOffset before, CancellationToken cancellationToken) =>
        db.DriverPositions.Where(position => position.DriverId == driverId && position.At <= before).ExecuteDeleteAsync(cancellationToken);

    public Task<int> TrimTrailsAsync(DateTimeOffset before, CancellationToken cancellationToken) =>
        db.DriverPositions.Where(position => position.At < before).ExecuteDeleteAsync(cancellationToken);

    private async Task<T?> LinkAsync<T>(DbSet<T> members, string userId, string? verifiedEmail, CancellationToken cancellationToken)
        where T : StaffMember
    {
        var member = await members.AsNoTracking().FirstOrDefaultAsync(row => row.UserId == userId, cancellationToken);
        if (member is not null || verifiedEmail is null)
        {
            return member is { Active: true } ? member : null;
        }

        var email = verifiedEmail.Trim().ToLowerInvariant();
        var unlinked = await members.FirstOrDefaultAsync(row => row.Email == email && row.UserId == null, cancellationToken);
        if (unlinked is null)
        {
            return null;
        }

        unlinked.UserId = userId;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // A parallel first request linked it already.
            db.ChangeTracker.Clear();
            return await members.AsNoTracking().FirstOrDefaultAsync(row => row.UserId == userId && row.Active, cancellationToken);
        }

        return unlinked.Active ? unlinked : null;
    }
}
