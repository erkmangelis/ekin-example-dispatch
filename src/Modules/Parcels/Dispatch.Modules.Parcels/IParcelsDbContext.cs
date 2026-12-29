using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Dispatch.Modules.Parcels;

/// <summary>What the parcels module needs from the database. The app's context implements it.</summary>
internal interface IParcelsDbContext
{
    DbSet<Shop> Shops { get; }

    DbSet<Parcel> Parcels { get; }

    DbSet<ParcelEvent> ParcelEvents { get; }

    ChangeTracker ChangeTracker { get; }

    EntityEntry<TEntity> Entry<TEntity>(TEntity entity)
        where TEntity : class;

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Whether the save failed on a unique index.</summary>
    bool IsUniqueViolation(DbUpdateException exception);
}
