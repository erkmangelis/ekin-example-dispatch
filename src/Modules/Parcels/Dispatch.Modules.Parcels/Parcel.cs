using NetTopologySuite.Geometries;

namespace Dispatch.Modules.Parcels;

/// <summary>A business that sends parcels from its own address. One account (by email) books for it.</summary>
internal sealed class Shop : IRecordMetadata, IAudited
{
    public const int NameMaxLength = 100;
    public const int AddressMaxLength = 300;
    public const int EmailMaxLength = 254;

    public Guid Id { get; init; }

    /// <summary>The depot that serves the shop's area: its dispatchers see the shop's parcels.</summary>
    public Guid DepotId { get; set; }

    public required string Name { get; set; }

    public required string Address { get; set; }

    /// <summary>Where parcels are picked up. Longitude as X, latitude as Y, WGS 84.</summary>
    public required Point Location { get; set; }

    /// <summary>Lower case. A verified email in the provider's token links the account to the shop.</summary>
    public required string Email { get; set; }

    /// <summary>The provider's <c>sub</c> of the shop's account, once linked.</summary>
    public string? UserId { get; set; }

    public bool Active { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public string? CreatedBy { get; set; }

    public string? UpdatedBy { get; set; }
}

internal enum ParcelSize
{
    Small,
    Medium,
    Large,
}

/// <summary>Where a parcel is. Only the moves in <see cref="ParcelRules"/> are allowed.</summary>
internal enum ParcelStatus
{
    /// <summary>Booked, waiting on the dispatch board.</summary>
    Booked,

    /// <summary>With a driver, not yet picked up.</summary>
    Assigned,

    /// <summary>Picked up: out for delivery.</summary>
    PickedUp,

    Delivered,

    /// <summary>Could not be delivered; it goes back to the shop.</summary>
    Failed,

    Cancelled,
}

internal sealed class Parcel : IRecordMetadata
{
    public const int CodeLength = 10;
    public const int NameMaxLength = 100;
    public const int PhoneMaxLength = 32;
    public const int AddressMaxLength = 300;
    public const int NoteMaxLength = 500;
    public const int ReasonMaxLength = 300;

    public Guid Id { get; init; }

    public Guid DepotId { get; init; }

    public Guid ShopId { get; init; }

    /// <summary>Short and readable, printed on the label and said on the phone: DSP-XXXXXX. Not a secret.</summary>
    public required string TrackingCode { get; init; }

    public required string RecipientName { get; set; }

    public required string RecipientPhone { get; set; }

    public required string DropoffAddress { get; set; }

    public required Point DropoffLocation { get; set; }

    public ParcelSize Size { get; set; }

    /// <summary>For the driver: gate code, leave with neighbour, fragile.</summary>
    public string? Note { get; set; }

    /// <summary>The shop's own reference, such as its order number. Unique per shop when given.</summary>
    public string? Reference { get; set; }

    public ParcelStatus Status { get; set; }

    public Guid? DriverId { get; set; }

    public DateTimeOffset? AssignedAt { get; set; }

    public DateTimeOffset? PickedUpAt { get; set; }

    /// <summary>When it was delivered, failed or cancelled.</summary>
    public DateTimeOffset? ClosedAt { get; set; }

    public string? ReceivedBy { get; set; }

    public string? FailureReason { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public string? CreatedBy { get; set; }

    public string? UpdatedBy { get; set; }

    /// <summary>Optimistic concurrency: PostgreSQL's xmin. Two dispatchers assigning at once cannot both win.</summary>
    public uint Version { get; set; }
}

/// <summary>One line of a parcel's timeline, as the tracking page and the shop see it.</summary>
internal sealed class ParcelEvent
{
    public long Id { get; init; }

    public Guid ParcelId { get; init; }

    public ParcelStatus Status { get; init; }

    public DateTimeOffset At { get; init; }

    /// <summary>A short note shown with the step: the failure reason, who took it.</summary>
    public string? Detail { get; init; }
}
