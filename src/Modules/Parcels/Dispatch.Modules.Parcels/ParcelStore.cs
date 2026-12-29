using Microsoft.EntityFrameworkCore;

namespace Dispatch.Modules.Parcels;

/// <summary>Which parcels a list shows. Every list is already narrowed to a depot, a shop or a driver.</summary>
internal sealed record ParcelFilter(ParcelStatus[]? Statuses, DateTimeOffset? CreatedFrom, DateTimeOffset? CreatedBefore, Guid? DriverId);

internal enum ParcelSaveResult
{
    Saved,

    /// <summary>Someone changed the parcel since it was read.</summary>
    Stale,

    /// <summary>The shop already has a parcel with that reference.</summary>
    DuplicateReference,
}

/// <summary>Reads and writes of shops and parcels. The status rules are in <see cref="ParcelRules"/>.</summary>
internal sealed class ParcelStore(IParcelsDbContext db)
{
    public Task<Shop?> FindShopAsync(Guid id, CancellationToken cancellationToken) =>
        db.Shops.AsNoTracking().FirstOrDefaultAsync(shop => shop.Id == id, cancellationToken);

    public Task<List<Shop>> ShopsOfAsync(Guid depotId, CancellationToken cancellationToken) =>
        db.Shops.AsNoTracking().Where(shop => shop.DepotId == depotId).OrderBy(shop => shop.Name).ToListAsync(cancellationToken);

    /// <summary>The active shop of an account, linking it by verified email on the first sign-in.</summary>
    public async Task<Shop?> ShopForAsync(string userId, string? verifiedEmail, CancellationToken cancellationToken)
    {
        var shop = await db.Shops.AsNoTracking().FirstOrDefaultAsync(row => row.UserId == userId, cancellationToken);
        if (shop is not null || verifiedEmail is null)
        {
            return shop is { Active: true } ? shop : null;
        }

        var email = verifiedEmail.Trim().ToLowerInvariant();
        var unlinked = await db.Shops.FirstOrDefaultAsync(row => row.Email == email && row.UserId == null, cancellationToken);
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
            db.ChangeTracker.Clear();
            return await db.Shops.AsNoTracking().FirstOrDefaultAsync(row => row.UserId == userId && row.Active, cancellationToken);
        }

        return unlinked.Active ? unlinked : null;
    }

    /// <summary>A copy for reading. Changing it changes nothing.</summary>
    public Task<Parcel?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Parcels.AsNoTracking().FirstOrDefaultAsync(parcel => parcel.Id == id, cancellationToken);

    /// <summary>The tracked row, to change and pass to <see cref="SaveAsync"/>.</summary>
    public Task<Parcel?> FindForChangeAsync(Guid id, CancellationToken cancellationToken) =>
        db.Parcels.FirstOrDefaultAsync(parcel => parcel.Id == id, cancellationToken);

    public Task<Parcel?> FindByCodeAsync(string trackingCode, CancellationToken cancellationToken) =>
        db.Parcels.AsNoTracking().FirstOrDefaultAsync(parcel => parcel.TrackingCode == trackingCode, cancellationToken);

    public Task<Parcel?> FindByReferenceAsync(Guid shopId, string reference, CancellationToken cancellationToken) =>
        db.Parcels.AsNoTracking().FirstOrDefaultAsync(parcel => parcel.ShopId == shopId && parcel.Reference == reference, cancellationToken);

    /// <summary>Adds a new parcel and the first line of its timeline. Saved by <see cref="SaveAsync"/>.</summary>
    public void Add(Parcel parcel, DateTimeOffset at)
    {
        db.Parcels.Add(parcel);
        AddEvent(parcel, at, null);
    }

    /// <summary>Records the parcel's current status on its timeline. Saved by <see cref="SaveAsync"/>.</summary>
    public void AddEvent(Parcel parcel, DateTimeOffset at, string? detail) =>
        db.ParcelEvents.Add(new ParcelEvent { ParcelId = parcel.Id, Status = parcel.Status, At = at, Detail = detail });

    /// <summary>
    /// Makes the save's UPDATE match only the version the caller read, so a change made in between
    /// fails the save instead of being overwritten.
    /// </summary>
    public void ExpectVersion(Parcel parcel, uint version)
    {
        var property = db.Entry(parcel).Property(row => row.Version);
        property.OriginalValue = version;
        property.IsModified = false;
    }

    public async Task<ParcelSaveResult> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return ParcelSaveResult.Saved;
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return ParcelSaveResult.Stale;
        }
        catch (DbUpdateException exception) when (db.IsUniqueViolation(exception))
        {
            db.ChangeTracker.Clear();
            return ParcelSaveResult.DuplicateReference;
        }
    }

    public static async Task<PagedResult<Parcel>> ListAsync(IQueryable<Parcel> scope, ParcelFilter filter, int page, int pageSize, CancellationToken cancellationToken)
    {
        var parcels = Filter(scope, filter);
        var total = await parcels.LongCountAsync(cancellationToken);
        var items = await parcels.OrderByDescending(parcel => parcel.CreatedAt).ThenByDescending(parcel => parcel.Id)
            .Skip(Paging.Skip(page, pageSize))
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        return new PagedResult<Parcel>(items, page, pageSize, total);
    }

    public IQueryable<Parcel> OfDepot(Guid depotId) => db.Parcels.AsNoTracking().Where(parcel => parcel.DepotId == depotId);

    public IQueryable<Parcel> OfShop(Guid shopId) => db.Parcels.AsNoTracking().Where(parcel => parcel.ShopId == shopId);

    /// <summary>Parcels waiting on the board, oldest first: the order a dispatcher works through them.</summary>
    public Task<List<Parcel>> UnassignedAsync(Guid depotId, int limit, CancellationToken cancellationToken) =>
        OfDepot(depotId).Where(parcel => parcel.Status == ParcelStatus.Booked)
            .OrderBy(parcel => parcel.CreatedAt).Take(limit).ToListAsync(cancellationToken);

    /// <summary>Parcels with drivers and not yet closed, for the map.</summary>
    public Task<List<Parcel>> InProgressAsync(Guid depotId, CancellationToken cancellationToken) =>
        OfDepot(depotId).Where(parcel => parcel.Status == ParcelStatus.Assigned || parcel.Status == ParcelStatus.PickedUp)
            .OrderBy(parcel => parcel.AssignedAt).ToListAsync(cancellationToken);

    /// <summary>
    /// A driver's stops: what they still have, then what they closed since <paramref name="closedSince"/>.
    /// Pickups come before drop-offs of parcels not yet picked up.
    /// </summary>
    public Task<List<Parcel>> StopsOfAsync(Guid driverId, DateTimeOffset closedSince, CancellationToken cancellationToken) =>
        db.Parcels.AsNoTracking()
            .Where(parcel => parcel.DriverId == driverId
                && (parcel.Status == ParcelStatus.Assigned || parcel.Status == ParcelStatus.PickedUp
                    || (parcel.ClosedAt >= closedSince && (parcel.Status == ParcelStatus.Delivered || parcel.Status == ParcelStatus.Failed))))
            .OrderBy(parcel => parcel.AssignedAt)
            .ToListAsync(cancellationToken);

    /// <summary>A driver's parcels for a manifest: assigned to them between the two times, by assignment.</summary>
    public Task<List<Parcel>> ManifestAsync(Guid driverId, DateTimeOffset from, DateTimeOffset before, int limit, CancellationToken cancellationToken) =>
        db.Parcels.AsNoTracking()
            .Where(parcel => parcel.DriverId == driverId && parcel.AssignedAt >= from && parcel.AssignedAt < before)
            .OrderBy(parcel => parcel.AssignedAt)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public Task<List<ParcelEvent>> TimelineAsync(Guid parcelId, CancellationToken cancellationToken) =>
        db.ParcelEvents.AsNoTracking().Where(item => item.ParcelId == parcelId).OrderBy(item => item.At).ThenBy(item => item.Id).ToListAsync(cancellationToken);

    /// <summary>Parcels by id in one read, for search hits.</summary>
    public Task<List<Parcel>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        db.Parcels.AsNoTracking().Where(parcel => ids.Contains(parcel.Id)).ToListAsync(cancellationToken);

    /// <summary>Every parcel, a batch at a time by id, for rebuilding search.</summary>
    public Task<List<Parcel>> BatchAfterAsync(Guid? after, int size, CancellationToken cancellationToken)
    {
        var parcels = db.Parcels.AsNoTracking();
        if (after is { } last)
        {
            parcels = parcels.Where(parcel => parcel.Id.CompareTo(last) > 0);
        }

        return parcels.OrderBy(parcel => parcel.Id).Take(size).ToListAsync(cancellationToken);
    }

    private static IQueryable<Parcel> Filter(IQueryable<Parcel> parcels, ParcelFilter filter)
    {
        if (filter.Statuses is { Length: > 0 } statuses)
        {
            parcels = parcels.Where(parcel => statuses.Contains(parcel.Status));
        }

        if (filter.CreatedFrom is { } from)
        {
            parcels = parcels.Where(parcel => parcel.CreatedAt >= from);
        }

        if (filter.CreatedBefore is { } before)
        {
            parcels = parcels.Where(parcel => parcel.CreatedAt < before);
        }

        if (filter.DriverId is { } driverId)
        {
            parcels = parcels.Where(parcel => parcel.DriverId == driverId);
        }

        return parcels;
    }
}
