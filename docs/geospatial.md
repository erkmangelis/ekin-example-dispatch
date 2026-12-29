# Places and maps

Dispatch is about places: the depot, each shop's pickup point, each parcel's drop-off, and where
every driver on shift is now. They are PostGIS `geography` points through NetTopologySuite, on the
fleet's and parcels' own tables (`Depots`, `Shops`, `Parcels`, `Drivers`, `DriverPositions`).

| Endpoint | Does |
| --- | --- |
| `GET /v1/dispatch/parcels/{id}/nearest-drivers` | The depot's drivers on shift, nearest first to the shop (before pickup) or to the drop-off (after), each with the distance in metres |
| `GET /v1/dispatch/board` | Every parcel waiting or moving and every driver with their last position, for the map |
| `GET /v1/dispatch/drivers/{id}/trail` | Where a driver has been recently, oldest first (`DriverTrails` flag) |
| `POST /v1/driver/position` | A driver reports where they are; phones stream the same over gRPC (`docs/grpc.md`) |
| `GET /v1/track/{code}?key=` | The recipient's map: the drop-off, and the driver only while on the way |

## How it is stored

Points are longitude (X) first, then latitude (Y), in WGS 84, the system GPS uses;
`FleetStore.PointAt(latitude, longitude)` builds them so the order is never swapped by hand. The
API speaks `latitude`/`longitude` fields, never coordinate arrays, for the same reason.

`geography`, not `geometry`: distances are metres along the curved earth, wherever the depot is.
`Drivers.LastPosition` has a GiST index, and the nearest-driver query orders by
`LastPosition.Distance(point)`, which PostgreSQL answers from the index (a K-nearest-neighbour scan):

```csharp
db.Drivers
    .Where(driver => driver.DepotId == depotId && driver.OnShift && driver.LastSeenAt >= since)
    .OrderBy(driver => driver.LastPosition!.Distance(point))  // ST_Distance, KNN on the GiST index
    .Take(limit)
```

The module tables live in `AppDbContext` (the modules share it through `IFleetDbContext` and
`IParcelsDbContext`), so `UseNetTopologySuite` is on that context only and its first migration runs
`CREATE EXTENSION postgis`. The other contexts (search, webhooks, notifications) stay without it:
the plugin otherwise adds the extension to every model. The database must be an image that ships
PostGIS: compose and the tests use `postgis/postgis`.

## Positions are a hot path

A phone reports every few seconds. `FleetStore.ReportPositionAsync` is one conditional `UPDATE`
(on shift, and not sooner than `FleetLimits.MinReportInterval` after the last report), without
loading the driver. A trail point is written only when the driver moved `FleetLimits.TrailMetres`
or `FleetLimits.TrailEvery` passed, and `TrimTrailsJob` drops points older than
`FleetLimits.TrailDays` every night. A driver can erase their own trail (`POST /v1/driver/trail/erase`).

Ending a shift clears the driver's position, and nobody sees a position of a driver off shift.
The tracking page shows the driver only by first name and only while the parcel is out for delivery.

## Maps in the browser

The web app draws with Leaflet and OpenStreetMap tiles. The content security policy allows
`tile.openstreetmap.org` for images and nothing else from outside; use your own tile server or a
provider you have an agreement with for real traffic, as the OpenStreetMap tile usage policy asks.
