using Microsoft.EntityFrameworkCore;
using Wolverine.EntityFrameworkCore;

namespace Dispatch.Api.Data;

internal sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IFleetDbContext, IParcelsDbContext
{
    public DbSet<Depot> Depots => Set<Depot>();

    public DbSet<Dispatcher> Dispatchers => Set<Dispatcher>();

    public DbSet<Driver> Drivers => Set<Driver>();

    public DbSet<DriverStop> DriverStops => Set<DriverStop>();

    public DbSet<DriverPosition> DriverPositions => Set<DriverPosition>();

    public DbSet<Shop> Shops => Set<Shop>();

    public DbSet<Parcel> Parcels => Set<Parcel>();

    public DbSet<ParcelEvent> ParcelEvents => Set<ParcelEvent>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();

    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        // Migrations run CREATE EXTENSION postgis; the database image must ship PostGIS.
        modelBuilder.HasPostgresExtension("postgis");
        // Each module's table mappings live in the module's own project.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FleetStore).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ParcelStore).Assembly);

        // Wolverine's outbox table, so an event saves in the same SaveChanges as the change it describes.
        // Wolverine creates and updates its own tables, so they stay out of the migrations.
        modelBuilder.MapWolverineEnvelopeStorage(MessagingOptions.Schema);
        foreach (var entity in modelBuilder.Model.GetEntityTypes().Where(entity => entity.ClrType.Namespace?.StartsWith("Wolverine", StringComparison.Ordinal) == true))
        {
            entity.SetIsTableExcludedFromMigrations(true);
        }
    }

    bool IParcelsDbContext.IsUniqueViolation(DbUpdateException exception) => DatabaseErrors.IsUniqueViolation(exception);
}
