using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Dispatch.Modules.Fleet;

internal static class FleetSchema
{
    /// <summary>WGS 84, the coordinate system of GPS.</summary>
    public const int Srid = 4326;

    public const string Point = "geography (point, 4326)";
}

internal sealed class DepotConfiguration : IEntityTypeConfiguration<Depot>
{
    public void Configure(EntityTypeBuilder<Depot> builder)
    {
        builder.ToTable("Depots");
        builder.Property(depot => depot.Id).ValueGeneratedNever();
        builder.Property(depot => depot.Name).HasMaxLength(Depot.NameMaxLength);
        builder.Property(depot => depot.Address).HasMaxLength(Depot.AddressMaxLength);
        builder.Property(depot => depot.TimeZone).HasMaxLength(Depot.TimeZoneMaxLength);
        builder.Property(depot => depot.Location).HasColumnType(FleetSchema.Point);
        builder.Property(depot => depot.CreatedBy).HasMaxLength(450);
        builder.Property(depot => depot.UpdatedBy).HasMaxLength(450);
    }
}

internal sealed class DispatcherConfiguration : IEntityTypeConfiguration<Dispatcher>
{
    public void Configure(EntityTypeBuilder<Dispatcher> builder)
    {
        builder.ToTable("Dispatchers");
        StaffColumns.Configure(builder);
    }
}

internal sealed class DriverConfiguration : IEntityTypeConfiguration<Driver>
{
    public void Configure(EntityTypeBuilder<Driver> builder)
    {
        builder.ToTable("Drivers");
        StaffColumns.Configure(builder);
        builder.Property(driver => driver.Phone).HasMaxLength(Driver.PhoneMaxLength);
        builder.Property(driver => driver.Vehicle).HasConversion<string>().HasMaxLength(10);
        builder.Property(driver => driver.LastPosition).HasColumnType(FleetSchema.Point);
        builder.Property(driver => driver.Version).IsRowVersion();
        // Nearest drivers on shift: the GiST index reads only drivers close to the point.
        builder.HasIndex(driver => driver.LastPosition).HasMethod("GIST");
    }
}

internal static class StaffColumns
{
    public static void Configure<T>(EntityTypeBuilder<T> builder)
        where T : StaffMember
    {
        builder.Property(member => member.Id).ValueGeneratedNever();
        builder.Property(member => member.Name).HasMaxLength(StaffMember.NameMaxLength);
        builder.Property(member => member.Email).HasMaxLength(StaffMember.EmailMaxLength);
        builder.Property(member => member.UserId).HasMaxLength(450);
        builder.Property(member => member.CreatedBy).HasMaxLength(450);
        builder.Property(member => member.UpdatedBy).HasMaxLength(450);
        builder.HasOne<Depot>().WithMany().HasForeignKey(member => member.DepotId).OnDelete(DeleteBehavior.Restrict);
        // One row per account and per email in each role.
        builder.HasIndex(member => member.UserId).IsUnique();
        builder.HasIndex(member => member.Email).IsUnique();
        builder.HasIndex(member => member.DepotId);
    }
}

internal sealed class DriverStopConfiguration : IEntityTypeConfiguration<DriverStop>
{
    public void Configure(EntityTypeBuilder<DriverStop> builder)
    {
        builder.ToTable("DriverStops");
        // One row per parcel: a reassigned parcel moves, it is never with two drivers.
        builder.HasKey(stop => stop.ParcelId);
        builder.HasIndex(stop => stop.DriverId);
        builder.HasOne<Driver>().WithMany().HasForeignKey(stop => stop.DriverId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class DriverPositionConfiguration : IEntityTypeConfiguration<DriverPosition>
{
    public void Configure(EntityTypeBuilder<DriverPosition> builder)
    {
        builder.ToTable("DriverPositions");
        builder.Property(position => position.Id).UseIdentityAlwaysColumn();
        builder.Property(position => position.Location).HasColumnType(FleetSchema.Point);
        builder.HasIndex(position => new { position.DriverId, position.At });
        builder.HasIndex(position => position.At);
        builder.HasOne<Driver>().WithMany().HasForeignKey(position => position.DriverId).OnDelete(DeleteBehavior.Cascade);
    }
}
