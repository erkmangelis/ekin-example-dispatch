namespace Dispatch.Api.Features.Parcels;

/// <summary>Turns parcels into answers. Reads each shop once per request, however many parcels it has.</summary>
internal sealed class ParcelViews(ParcelStore store, TrackingLinks links)
{
    private readonly Dictionary<Guid, Shop?> _shops = [];

    public async Task<ParcelResponse> ToResponseAsync(Parcel parcel, CancellationToken cancellationToken)
    {
        var shop = await ShopAsync(parcel.ShopId, cancellationToken);
        return new ParcelResponse(
            parcel.Id,
            parcel.TrackingCode,
            parcel.Status.ToString(),
            parcel.DepotId,
            parcel.ShopId,
            shop?.Name ?? "",
            shop is null ? new PointResponse(0, 0) : Point(shop.Location),
            shop?.Address ?? "",
            parcel.RecipientName,
            parcel.RecipientPhone,
            parcel.DropoffAddress,
            Point(parcel.DropoffLocation),
            parcel.Size.ToString(),
            parcel.Note,
            parcel.Reference,
            parcel.DriverId,
            parcel.AssignedAt,
            parcel.PickedUpAt,
            parcel.ClosedAt,
            parcel.ReceivedBy,
            parcel.FailureReason,
            parcel.CreatedAt,
            parcel.Version,
            links.UrlFor(parcel));
    }

    public async Task<IReadOnlyList<ParcelResponse>> ToResponsesAsync(IEnumerable<Parcel> parcels, CancellationToken cancellationToken)
    {
        var responses = new List<ParcelResponse>();
        foreach (var parcel in parcels)
        {
            responses.Add(await ToResponseAsync(parcel, cancellationToken));
        }

        return responses;
    }

    public static ParcelEventResponse ToResponse(ParcelEvent item) => new(item.Status.ToString(), item.At, item.Detail);

    public static ParcelWebhookData ToWebhookData(Parcel parcel, DateTimeOffset at) => new(
        parcel.Id,
        parcel.TrackingCode,
        parcel.Status.ToString(),
        parcel.ShopId,
        parcel.Reference,
        parcel.RecipientName,
        parcel.DropoffAddress,
        parcel.DriverId,
        parcel.ReceivedBy,
        parcel.FailureReason,
        at);

    public static PointResponse Point(NetTopologySuite.Geometries.Point point) => new(point.Y, point.X);

    private async Task<Shop?> ShopAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!_shops.TryGetValue(id, out var shop))
        {
            shop = await store.FindShopAsync(id, cancellationToken);
            _shops[id] = shop;
        }

        return shop;
    }
}
