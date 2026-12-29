using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Dispatch.Modules.Fleet;

/// <summary>What the fleet module needs from the database. The app's context implements it.</summary>
internal interface IFleetDbContext
{
    DbSet<Depot> Depots { get; }

    DbSet<Dispatcher> Dispatchers { get; }

    DbSet<Driver> Drivers { get; }

    DbSet<DriverStop> DriverStops { get; }

    DbSet<DriverPosition> DriverPositions { get; }

    ChangeTracker ChangeTracker { get; }

    EntityEntry<TEntity> Entry<TEntity>(TEntity entity)
        where TEntity : class;

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
