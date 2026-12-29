using Microsoft.Extensions.Caching.Hybrid;
using Wolverine.EntityFrameworkCore;

namespace Dispatch.Api.Features.Parcels;

internal enum ParcelOutcome
{
    Done,

    /// <summary>No such parcel, or not the caller's to see.</summary>
    NotFound,

    /// <summary>The parcel's status does not allow this step (see <see cref="ParcelRules"/>).</summary>
    WrongStatus,

    /// <summary>It changed since the caller read it.</summary>
    Stale,

    /// <summary>The driver is not one of the depot's active drivers.</summary>
    UnknownDriver,
}

internal sealed record ParcelResult(ParcelOutcome Outcome, Parcel? Parcel = null)
{
    public static readonly ParcelResult NotFound = new(ParcelOutcome.NotFound);
    public static readonly ParcelResult WrongStatus = new(ParcelOutcome.WrongStatus);
    public static readonly ParcelResult Stale = new(ParcelOutcome.Stale);
    public static readonly ParcelResult UnknownDriver = new(ParcelOutcome.UnknownDriver);
}

/// <summary>
/// Every change of a parcel, for every caller (REST, gRPC, jobs). Each change, its line on the
/// timeline and its integration event commit in one transaction; Wolverine sends the event once it
/// has (see docs/messaging.md). Everything that reacts to a change (webhooks, search, notifications,
/// the fleet's stop list, the pickup watch) does so from that event, so none of it is lost when the
/// app stops right after a save. Endpoints only turn a <see cref="ParcelResult"/> into an answer.
/// </summary>
internal sealed class ParcelService(
    ParcelStore store,
    FleetStore fleet,
    IDbContextOutbox<AppDbContext> outbox,
    HybridCache cache,
    TimeProvider time)
{
    /// <summary>Books a parcel for the shop. A reference the shop used before returns that parcel instead.</summary>
    public async Task<(Parcel Parcel, bool Created)> BookAsync(Shop shop, BookParcelRequest request, CancellationToken cancellationToken)
    {
        var reference = request.Reference?.Trim();
        if (reference is { Length: > 0 } && await store.FindByReferenceAsync(shop.Id, reference, cancellationToken) is { } existing)
        {
            return (existing, false);
        }

        var now = RecordMetadata.Now(time);
        for (var attempt = 0; ; attempt++)
        {
            var parcel = new Parcel
            {
                Id = Guid.CreateVersion7(now),
                DepotId = shop.DepotId,
                ShopId = shop.Id,
                TrackingCode = TrackingCodes.NewCode(),
                RecipientName = request.RecipientName.Trim(),
                RecipientPhone = request.RecipientPhone.Trim(),
                DropoffAddress = request.DropoffAddress.Trim(),
                DropoffLocation = FleetStore.PointAt(request.DropoffLatitude, request.DropoffLongitude),
                Size = Enum.Parse<ParcelSize>(request.Size, ignoreCase: true),
                Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
                Reference = reference is { Length: > 0 } ? reference : null,
                Status = ParcelStatus.Booked,
            };

            await using var transaction = await outbox.DbContext.Database.BeginTransactionAsync(cancellationToken);
            store.Add(parcel, now);
            if (await store.SaveAsync(cancellationToken) == ParcelSaveResult.Saved)
            {
                await outbox.PublishAsync(new ParcelBooked(parcel.Id, parcel.DepotId, parcel.ShopId, parcel.TrackingCode, now));
                await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
                return (parcel, true);
            }

            await transaction.RollbackAsync(cancellationToken);
            // The same reference won a race, or (once in a very long while) the tracking code was taken.
            if (parcel.Reference is not null && await store.FindByReferenceAsync(shop.Id, parcel.Reference, cancellationToken) is { } raced)
            {
                return (raced, false);
            }

            if (attempt >= 3)
            {
                throw new InvalidOperationException("No free tracking code after four tries.");
            }
        }
    }

    /// <summary>Gives the parcel to a driver of its depot, or moves it to another one before pickup.</summary>
    public async Task<ParcelResult> AssignAsync(Dispatcher dispatcher, Guid parcelId, Guid driverId, uint? version, CancellationToken cancellationToken)
    {
        if (await fleet.FindDriverAsync(driverId, cancellationToken) is not { Active: true } driver || driver.DepotId != dispatcher.DepotId)
        {
            return ParcelResult.UnknownDriver;
        }

        return await ChangeAsync(parcelId, parcel => parcel.DepotId == dispatcher.DepotId, version, async (parcel, now) =>
        {
            if (!ParcelRules.CanAssign(parcel.Status))
            {
                return false;
            }

            if (parcel.DriverId == driverId)
            {
                return true;
            }

            if (parcel.DriverId is { } previous)
            {
                await outbox.PublishAsync(new ParcelUnassigned(parcel.Id, parcel.DepotId, parcel.ShopId, parcel.TrackingCode, previous, now));
            }

            parcel.Status = ParcelStatus.Assigned;
            parcel.DriverId = driverId;
            parcel.AssignedAt = now;
            store.AddEvent(parcel, now, null);
            await outbox.PublishAsync(new ParcelAssigned(parcel.Id, parcel.DepotId, parcel.ShopId, parcel.TrackingCode, driverId, now));
            return true;
        }, cancellationToken);
    }

    /// <summary>Puts an assigned parcel back on the board.</summary>
    public Task<ParcelResult> UnassignAsync(Dispatcher dispatcher, Guid parcelId, CancellationToken cancellationToken) =>
        ChangeAsync(parcelId, parcel => parcel.DepotId == dispatcher.DepotId, null, async (parcel, now) =>
        {
            if (!ParcelRules.CanUnassign(parcel.Status) || parcel.DriverId is not { } driverId)
            {
                return false;
            }

            parcel.Status = ParcelStatus.Booked;
            parcel.DriverId = null;
            parcel.AssignedAt = null;
            store.AddEvent(parcel, now, null);
            await outbox.PublishAsync(new ParcelUnassigned(parcel.Id, parcel.DepotId, parcel.ShopId, parcel.TrackingCode, driverId, now));
            return true;
        }, cancellationToken);

    public Task<ParcelResult> PickUpAsync(Driver driver, Guid parcelId, CancellationToken cancellationToken) =>
        ChangeAsync(parcelId, parcel => parcel.DriverId == driver.Id, null, async (parcel, now) =>
        {
            if (!ParcelRules.CanPickUp(parcel.Status))
            {
                return false;
            }

            parcel.Status = ParcelStatus.PickedUp;
            parcel.PickedUpAt = now;
            store.AddEvent(parcel, now, null);
            await outbox.PublishAsync(new ParcelPickedUp(parcel.Id, parcel.DepotId, parcel.ShopId, parcel.TrackingCode, driver.Id, now));
            return true;
        }, cancellationToken);

    public Task<ParcelResult> DeliverAsync(Driver driver, Guid parcelId, string receivedBy, CancellationToken cancellationToken) =>
        ChangeAsync(parcelId, parcel => parcel.DriverId == driver.Id, null, async (parcel, now) =>
        {
            if (!ParcelRules.CanClose(parcel.Status))
            {
                return false;
            }

            parcel.Status = ParcelStatus.Delivered;
            parcel.ClosedAt = now;
            parcel.ReceivedBy = receivedBy.Trim();
            store.AddEvent(parcel, now, $"Received by {parcel.ReceivedBy}");
            await outbox.PublishAsync(new ParcelDelivered(parcel.Id, parcel.DepotId, parcel.ShopId, parcel.TrackingCode, driver.Id, parcel.ReceivedBy, now));
            return true;
        }, cancellationToken);

    public Task<ParcelResult> FailAsync(Driver driver, Guid parcelId, string reason, CancellationToken cancellationToken) =>
        ChangeAsync(parcelId, parcel => parcel.DriverId == driver.Id, null, async (parcel, now) =>
        {
            if (!ParcelRules.CanClose(parcel.Status))
            {
                return false;
            }

            parcel.Status = ParcelStatus.Failed;
            parcel.ClosedAt = now;
            parcel.FailureReason = reason.Trim();
            store.AddEvent(parcel, now, parcel.FailureReason);
            await outbox.PublishAsync(new ParcelFailed(parcel.Id, parcel.DepotId, parcel.ShopId, parcel.TrackingCode, driver.Id, parcel.FailureReason, now));
            return true;
        }, cancellationToken);

    public Task<ParcelResult> CancelAsync(Shop shop, Guid parcelId, CancellationToken cancellationToken) =>
        ChangeAsync(parcelId, parcel => parcel.ShopId == shop.Id, null, async (parcel, now) =>
        {
            if (!ParcelRules.CanCancel(parcel.Status))
            {
                return false;
            }

            var driverId = parcel.DriverId;
            parcel.Status = ParcelStatus.Cancelled;
            parcel.ClosedAt = now;
            store.AddEvent(parcel, now, null);
            await outbox.PublishAsync(new ParcelCancelled(parcel.Id, parcel.DepotId, parcel.ShopId, parcel.TrackingCode, driverId, now));
            return true;
        }, cancellationToken);

    /// <summary>
    /// Reads the parcel fresh, checks the caller may change it (otherwise it is not found), applies
    /// <paramref name="change"/> and saves the change, its timeline line and its events together.
    /// </summary>
    private async Task<ParcelResult> ChangeAsync(
        Guid parcelId,
        Func<Parcel, bool> mayChange,
        uint? version,
        Func<Parcel, DateTimeOffset, Task<bool>> change,
        CancellationToken cancellationToken)
    {
        await using var transaction = await outbox.DbContext.Database.BeginTransactionAsync(cancellationToken);
        var parcel = await store.FindForChangeAsync(parcelId, cancellationToken);
        if (parcel is null || !mayChange(parcel))
        {
            return ParcelResult.NotFound;
        }

        if (version is { } expected)
        {
            store.ExpectVersion(parcel, expected);
        }

        var now = RecordMetadata.Now(time);
        if (!await change(parcel, now))
        {
            return ParcelResult.WrongStatus;
        }

        var saved = await store.SaveAsync(cancellationToken);
        if (saved != ParcelSaveResult.Saved)
        {
            return ParcelResult.Stale;
        }

        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        // The tracking page shows the new status at once, not after its cache runs out.
        await cache.RemoveAsync(TrackingEndpoints.CacheKey(parcel.TrackingCode), cancellationToken);
        return new ParcelResult(ParcelOutcome.Done, parcel);
    }
}
