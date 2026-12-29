using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using NetTopologySuite.Geometries;

namespace Dispatch.Api.Features.Places;

/// <summary>The geospatial example: a named point on the map, such as a depot, a customer or a charging station.</summary>
internal sealed class Place : IRecordMetadata
{
    public const int NameMaxLength = 200;

    public Guid Id { get; init; }

    public required string Name { get; set; }

    /// <summary>
    /// Where it is: longitude as X, latitude as Y, in WGS 84 (SRID 4326, the GPS coordinate system).
    /// Stored as PostGIS <c>geography</c>, so distances come out in metres on the curved earth.
    /// </summary>
    public required Point Location { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public string? CreatedBy { get; set; }

    public string? UpdatedBy { get; set; }
}

/// <summary>The places table. A context of its own, with its own migrations (see <see cref="ModuleDatabase"/>).</summary>
internal sealed class PlacesDbContext(DbContextOptions<PlacesDbContext> options) : DbContext(options)
{
    public const string HistoryTable = "__EFMigrationsHistory_Places";

    /// <summary>WGS 84, the coordinate system of GPS and of every latitude and longitude in the API.</summary>
    public const int Srid = 4326;

    public DbSet<Place> Places => Set<Place>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Migrations run CREATE EXTENSION postgis; the database image must ship PostGIS.
        modelBuilder.HasPostgresExtension("postgis");
        modelBuilder.Entity<Place>(place =>
        {
            place.ToTable("Places");
            place.Property(item => item.Id).ValueGeneratedNever();
            place.Property(item => item.Name).HasMaxLength(Place.NameMaxLength);
            place.Property(item => item.Location).HasColumnType($"geography (point, {Srid})");
            place.Property(item => item.CreatedBy).HasMaxLength(450);
            place.Property(item => item.UpdatedBy).HasMaxLength(450);
            // GiST is the spatial index: "within this distance" and "inside this area" read only nearby rows.
            place.HasIndex(item => item.Location).HasMethod("GIST");
        });
    }
}

/// <summary>Points with the PostGIS plugin, in one place for the app and <c>dotnet ef</c>.</summary>
internal static class PlacesDatabase
{
    public static DbContextOptionsBuilder Use(DbContextOptionsBuilder options, string? connectionString) =>
        options.UseNpgsql(connectionString, npgsql => npgsql
            .MigrationsHistoryTable(PlacesDbContext.HistoryTable)
            // Maps NetTopologySuite's Point to PostGIS and translates its methods (Distance, IsWithinDistance, Intersects) to SQL.
            .UseNetTopologySuite());
}

internal sealed class PlacesDbContextFactory : IDesignTimeDbContextFactory<PlacesDbContext>
{
    public PlacesDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PlacesDbContext>();
        PlacesDatabase.Use(options, AppDbContextFactory.ConnectionString);
        return new PlacesDbContext(options.Options);
    }
}
