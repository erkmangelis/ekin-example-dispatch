namespace Dispatch.Modules.Parcels;

/// <summary>What may happen to a parcel next. Pure, so it has unit tests of its own.</summary>
internal static class ParcelRules
{
    /// <summary>Open parcels still need someone to act; closed ones never change again.</summary>
    public static bool IsOpen(ParcelStatus status) => status is ParcelStatus.Booked or ParcelStatus.Assigned or ParcelStatus.PickedUp;

    /// <summary>A dispatcher may give it to a driver, or to another one, until it is picked up.</summary>
    public static bool CanAssign(ParcelStatus status) => status is ParcelStatus.Booked or ParcelStatus.Assigned;

    public static bool CanUnassign(ParcelStatus status) => status == ParcelStatus.Assigned;

    public static bool CanPickUp(ParcelStatus status) => status == ParcelStatus.Assigned;

    /// <summary>Delivered or failed: only once it is picked up.</summary>
    public static bool CanClose(ParcelStatus status) => status == ParcelStatus.PickedUp;

    /// <summary>The shop may cancel until a driver has it in hand.</summary>
    public static bool CanCancel(ParcelStatus status) => status is ParcelStatus.Booked or ParcelStatus.Assigned;

    /// <summary>Whether the tracking page may show where the driver is: only while out for delivery.</summary>
    public static bool ShowsDriver(ParcelStatus status) => status == ParcelStatus.PickedUp;
}
