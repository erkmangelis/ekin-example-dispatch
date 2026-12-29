namespace Dispatch.Modules.Fleet.Contracts;

// Integration events: facts other modules and services may react to, published through the outbox (see
// docs/messaging.md). They are a public contract, so change them like an API: add fields, never rename
// or remove one, and publish a new event type for a breaking change.

/// <summary>A driver started their shift and will report positions.</summary>
public sealed record DriverShiftStarted(Guid DriverId, Guid DepotId, DateTimeOffset At);

/// <summary>A driver ended their shift, by hand or because their phone went quiet.</summary>
/// <param name="DriverId">The driver.</param>
/// <param name="DepotId">The driver's depot.</param>
/// <param name="At">When the shift ended.</param>
/// <param name="OpenStops">Parcels still with the driver when the shift ended.</param>
/// <param name="Automatic">True when the app ended it because the phone went quiet.</param>
public sealed record DriverShiftEnded(Guid DriverId, Guid DepotId, DateTimeOffset At, int OpenStops, bool Automatic);
