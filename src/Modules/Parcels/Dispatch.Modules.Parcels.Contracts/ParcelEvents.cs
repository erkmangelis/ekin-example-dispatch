namespace Dispatch.Modules.Parcels.Contracts;

// Integration events: facts other modules and services may react to, published through the outbox in
// the same transaction as the change (see docs/messaging.md). They are a public contract, so change
// them like an API: add fields, never rename or remove one, and publish a new event type for a
// breaking change. Every one names the parcel, its depot and shop, and when it happened.

/// <summary>A shop booked a parcel.</summary>
public sealed record ParcelBooked(Guid ParcelId, Guid DepotId, Guid ShopId, string TrackingCode, DateTimeOffset At);

/// <summary>A dispatcher gave the parcel to a driver (also when it moves from one driver to another).</summary>
public sealed record ParcelAssigned(Guid ParcelId, Guid DepotId, Guid ShopId, string TrackingCode, Guid DriverId, DateTimeOffset At);

/// <summary>The parcel went back to the dispatch board before it was picked up.</summary>
public sealed record ParcelUnassigned(Guid ParcelId, Guid DepotId, Guid ShopId, string TrackingCode, Guid DriverId, DateTimeOffset At);

/// <summary>The driver has the parcel and is on the way to the recipient.</summary>
public sealed record ParcelPickedUp(Guid ParcelId, Guid DepotId, Guid ShopId, string TrackingCode, Guid DriverId, DateTimeOffset At);

/// <summary>The parcel reached the recipient.</summary>
public sealed record ParcelDelivered(Guid ParcelId, Guid DepotId, Guid ShopId, string TrackingCode, Guid DriverId, string ReceivedBy, DateTimeOffset At);

/// <summary>The driver could not deliver it; it goes back to the shop.</summary>
public sealed record ParcelFailed(Guid ParcelId, Guid DepotId, Guid ShopId, string TrackingCode, Guid DriverId, string Reason, DateTimeOffset At);

/// <summary>The shop cancelled the parcel before pickup.</summary>
public sealed record ParcelCancelled(Guid ParcelId, Guid DepotId, Guid ShopId, string TrackingCode, Guid? DriverId, DateTimeOffset At);
