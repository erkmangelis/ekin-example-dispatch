using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Dispatch.Modules.Parcels;

internal static class ParcelSchema
{
    public const string Point = "geography (point, 4326)";
}

internal sealed class ShopConfiguration : IEntityTypeConfiguration<Shop>
{
    public void Configure(EntityTypeBuilder<Shop> builder)
    {
        builder.ToTable("Shops");
        builder.Property(shop => shop.Id).ValueGeneratedNever();
        builder.Property(shop => shop.Name).HasMaxLength(Shop.NameMaxLength);
        builder.Property(shop => shop.Address).HasMaxLength(Shop.AddressMaxLength);
        builder.Property(shop => shop.Email).HasMaxLength(Shop.EmailMaxLength);
        builder.Property(shop => shop.UserId).HasMaxLength(450);
        builder.Property(shop => shop.Location).HasColumnType(ParcelSchema.Point);
        builder.Property(shop => shop.CreatedBy).HasMaxLength(450);
        builder.Property(shop => shop.UpdatedBy).HasMaxLength(450);
        builder.HasIndex(shop => shop.UserId).IsUnique();
        builder.HasIndex(shop => shop.Email).IsUnique();
        // The depot is the fleet module's: referenced by id only, so the modules stay apart.
        builder.HasIndex(shop => shop.DepotId);
    }
}

internal sealed class ParcelConfiguration : IEntityTypeConfiguration<Parcel>
{
    public void Configure(EntityTypeBuilder<Parcel> builder)
    {
        builder.ToTable("Parcels");
        builder.Property(parcel => parcel.Id).ValueGeneratedNever();
        builder.Property(parcel => parcel.Version).IsRowVersion();
        builder.Property(parcel => parcel.TrackingCode).HasMaxLength(Parcel.CodeLength);
        builder.Property(parcel => parcel.RecipientName).HasMaxLength(Parcel.NameMaxLength);
        builder.Property(parcel => parcel.RecipientPhone).HasMaxLength(Parcel.PhoneMaxLength);
        builder.Property(parcel => parcel.DropoffAddress).HasMaxLength(Parcel.AddressMaxLength);
        builder.Property(parcel => parcel.DropoffLocation).HasColumnType(ParcelSchema.Point);
        builder.Property(parcel => parcel.Note).HasMaxLength(Parcel.NoteMaxLength);
        builder.Property(parcel => parcel.Reference).HasMaxLength(Parcel.NameMaxLength);
        builder.Property(parcel => parcel.ReceivedBy).HasMaxLength(Parcel.NameMaxLength);
        builder.Property(parcel => parcel.FailureReason).HasMaxLength(Parcel.ReasonMaxLength);
        builder.Property(parcel => parcel.Size).HasConversion<string>().HasMaxLength(10);
        builder.Property(parcel => parcel.Status).HasConversion<string>().HasMaxLength(12);
        builder.Property(parcel => parcel.CreatedBy).HasMaxLength(450);
        builder.Property(parcel => parcel.UpdatedBy).HasMaxLength(450);
        builder.HasOne<Shop>().WithMany().HasForeignKey(parcel => parcel.ShopId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(parcel => parcel.TrackingCode).IsUnique();
        // A resent booking with the same order number finds the first one.
        builder.HasIndex(parcel => new { parcel.ShopId, parcel.Reference }).IsUnique().HasFilter("\"Reference\" IS NOT NULL");
        builder.HasIndex(parcel => new { parcel.ShopId, parcel.CreatedAt });
        // The board: a depot's parcels by status.
        builder.HasIndex(parcel => new { parcel.DepotId, parcel.Status });
        builder.HasIndex(parcel => new { parcel.DriverId, parcel.Status });
    }
}

internal sealed class ParcelEventConfiguration : IEntityTypeConfiguration<ParcelEvent>
{
    public void Configure(EntityTypeBuilder<ParcelEvent> builder)
    {
        builder.ToTable("ParcelEvents");
        builder.Property(item => item.Id).UseIdentityAlwaysColumn();
        builder.Property(item => item.Status).HasConversion<string>().HasMaxLength(12);
        builder.Property(item => item.Detail).HasMaxLength(Parcel.ReasonMaxLength);
        builder.HasOne<Parcel>().WithMany().HasForeignKey(item => item.ParcelId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(item => new { item.ParcelId, item.At });
    }
}
