using System.ComponentModel.DataAnnotations;

namespace Dispatch.Api.Features.Parcels;

/// <summary>A parcel to book. The pickup is always the shop's own address.</summary>
public sealed record BookParcelRequest
{
    [Required]
    [StringLength(Parcel.NameMaxLength, MinimumLength = 1)]
    public string RecipientName { get; init; } = "";

    [Required]
    [Phone]
    [StringLength(Parcel.PhoneMaxLength, MinimumLength = 3)]
    public string RecipientPhone { get; init; } = "";

    [Required]
    [StringLength(Parcel.AddressMaxLength, MinimumLength = 3)]
    public string DropoffAddress { get; init; } = "";

    [Range(-90, 90)]
    public double DropoffLatitude { get; init; }

    [Range(-180, 180)]
    public double DropoffLongitude { get; init; }

    /// <summary>Small, Medium or Large.</summary>
    public string Size { get; init; } = nameof(ParcelSize.Small);

    [StringLength(Parcel.NoteMaxLength)]
    public string? Note { get; init; }

    /// <summary>
    /// The shop's own reference, such as its order number. Booking again with the same reference
    /// returns the first parcel instead of a second one, so a store can retry safely.
    /// </summary>
    [StringLength(Parcel.NameMaxLength, MinimumLength = 1)]
    public string? Reference { get; init; }
}

public sealed record AssignParcelRequest
{
    [Required]
    public Guid? DriverId { get; init; }

    /// <summary>The parcel's version as read; refused with 409 when someone changed it in between.</summary>
    public uint? Version { get; init; }
}

public sealed record DeliverParcelRequest
{
    /// <summary>Who took the parcel: the recipient, a neighbour, reception.</summary>
    [Required]
    [StringLength(Parcel.NameMaxLength, MinimumLength = 1)]
    public string ReceivedBy { get; init; } = "";
}

public sealed record FailParcelRequest
{
    [Required]
    [StringLength(Parcel.ReasonMaxLength, MinimumLength = 3)]
    public string Reason { get; init; } = "";
}

/// <summary>Which parcels to list.</summary>
public sealed record ParcelListQuery
{
    /// <summary>Comma-separated statuses, such as Booked,Assigned.</summary>
    [StringLength(100)]
    public string? Status { get; init; }

    /// <summary>Parcels booked on this day, in the depot's time zone (yyyy-MM-dd).</summary>
    public DateOnly? Date { get; init; }

    public Guid? DriverId { get; init; }

    [Range(1, Paging.MaxPage)]
    public int? Page { get; init; }

    [Range(1, Paging.MaxPageSize)]
    public int? PageSize { get; init; }
}

public sealed record PointResponse(double Latitude, double Longitude);

public sealed record ParcelResponse(
    Guid Id,
    string TrackingCode,
    string Status,
    Guid DepotId,
    Guid ShopId,
    string ShopName,
    PointResponse Pickup,
    string PickupAddress,
    string RecipientName,
    string RecipientPhone,
    string DropoffAddress,
    PointResponse Dropoff,
    string Size,
    string? Note,
    string? Reference,
    Guid? DriverId,
    DateTimeOffset? AssignedAt,
    DateTimeOffset? PickedUpAt,
    DateTimeOffset? ClosedAt,
    string? ReceivedBy,
    string? FailureReason,
    DateTimeOffset CreatedAt,
    uint Version,
    string TrackingUrl);

public sealed record ParcelEventResponse(string Status, DateTimeOffset At, string? Detail);

public sealed record ParcelDetailResponse(ParcelResponse Parcel, IReadOnlyList<ParcelEventResponse> Timeline);

/// <summary>What webhooks and the search index get: the parcel without the recipient's phone.</summary>
public sealed record ParcelWebhookData(
    Guid Id,
    string TrackingCode,
    string Status,
    Guid ShopId,
    string? Reference,
    string RecipientName,
    string DropoffAddress,
    Guid? DriverId,
    string? ReceivedBy,
    string? FailureReason,
    DateTimeOffset At);
