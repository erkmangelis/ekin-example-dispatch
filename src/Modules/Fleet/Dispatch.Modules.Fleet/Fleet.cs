using NetTopologySuite.Geometries;

namespace Dispatch.Modules.Fleet;

/// <summary>A base the company works from: its dispatchers, drivers and shops belong to one depot.</summary>
internal sealed class Depot : IRecordMetadata, IAudited
{
    public const int NameMaxLength = 100;
    public const int AddressMaxLength = 300;
    public const int TimeZoneMaxLength = 64;

    public Guid Id { get; init; }

    public required string Name { get; set; }

    public required string Address { get; set; }

    /// <summary>Longitude as X, latitude as Y, WGS 84. Stored as PostGIS geography.</summary>
    public required Point Location { get; set; }

    /// <summary>The IANA time zone that decides what "today" means for manifests, such as Europe/Amsterdam.</summary>
    public required string TimeZone { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public string? CreatedBy { get; set; }

    public string? UpdatedBy { get; set; }
}

/// <summary>How a driver gets around. Decides nothing yet but is shown on the board.</summary>
internal enum Vehicle
{
    Bike,
    Car,
    Van,
}

/// <summary>
/// Someone the company added by email: a dispatcher or a driver. The account itself lives in the
/// identity provider; <see cref="UserId"/> is filled the first time they sign in with that email.
/// </summary>
internal abstract class StaffMember : IRecordMetadata
{
    public const int NameMaxLength = 100;
    public const int EmailMaxLength = 254;

    public Guid Id { get; init; }

    public Guid DepotId { get; set; }

    public required string Name { get; set; }

    /// <summary>Lower case. A verified email in the provider's token links the account to this row.</summary>
    public required string Email { get; set; }

    /// <summary>The provider's <c>sub</c>, once linked.</summary>
    public string? UserId { get; set; }

    public bool Active { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public string? CreatedBy { get; set; }

    public string? UpdatedBy { get; set; }
}

/// <summary>Audited, like depots and shops: who was given access, and when.</summary>
internal sealed class Dispatcher : StaffMember, IAudited;

/// <summary>
/// Audited like dispatchers, but without where they are: the history is kept for good, and a driver's
/// last position is kept only while they are on shift (see <see cref="FleetLimits.TrailDays"/> for the trail).
/// </summary>
internal sealed class Driver : StaffMember, IAudited
{
    public const int PhoneMaxLength = 32;

    public string? Phone { get; set; }

    public Vehicle Vehicle { get; set; }

    public bool OnShift { get; set; }

    public DateTimeOffset? ShiftStartedAt { get; set; }

    /// <summary>The last position the driver's phone reported, while on shift.</summary>
    [NotAudited]
    public Point? LastPosition { get; set; }

    [NotAudited]
    public DateTimeOffset? LastSeenAt { get; set; }

    /// <summary>Metres per second, as the phone reported it.</summary>
    [NotAudited]
    public double? LastSpeed { get; set; }

    /// <summary>Optimistic concurrency: PostgreSQL's xmin.</summary>
    public uint Version { get; set; }
}

/// <summary>
/// A parcel a driver still has to deal with: this module's own copy, kept from the parcels module's
/// events, so suggesting a driver never reads another module's tables.
/// </summary>
internal sealed class DriverStop
{
    public Guid DriverId { get; init; }

    public Guid ParcelId { get; init; }

    public DateTimeOffset AssignedAt { get; init; }
}

/// <summary>One point of a driver's trail. Kept for <see cref="FleetLimits.TrailDays"/> days, then dropped in bulk.</summary>
internal sealed class DriverPosition
{
    public long Id { get; init; }

    public Guid DriverId { get; init; }

    public DateTimeOffset At { get; init; }

    public required Point Location { get; init; }
}

internal static class FleetLimits
{
    /// <summary>How long trail points are kept.</summary>
    public const int TrailDays = 2;

    /// <summary>A new trail point only when the driver moved at least this far, or <see cref="TrailEvery"/> passed.</summary>
    public const double TrailMetres = 25;

    public static readonly TimeSpan TrailEvery = TimeSpan.FromSeconds(30);

    /// <summary>Reports closer together than this are ignored: phones that send too often do not cost writes.</summary>
    public static readonly TimeSpan MinReportInterval = TimeSpan.FromMilliseconds(900);
}
