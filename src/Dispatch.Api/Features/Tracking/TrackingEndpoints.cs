using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Caching.Hybrid;

namespace Dispatch.Api.Features.Tracking;

public sealed record TrackQuery
{
    /// <summary>The secret from the tracking link.</summary>
    [Required]
    [StringLength(64)]
    public string? Key { get; init; }
}

/// <param name="FirstName">The driver's first name only.</param>
/// <param name="Vehicle">Bike, Car or Van.</param>
/// <param name="Position">Where the driver is: only while the parcel is out for delivery, otherwise null.</param>
/// <param name="SeenAt">When that position was reported.</param>
public sealed record TrackedDriver(string FirstName, string Vehicle, PointResponse? Position, DateTimeOffset? SeenAt);

/// <summary>
/// What the recipient sees. Only this parcel, without the recipient's phone or the shop's other
/// parcels, and the driver only by first name and only while on the way.
/// </summary>
public sealed record TrackingResponse(
    string TrackingCode,
    string Status,
    string ShopName,
    string RecipientName,
    string DropoffAddress,
    PointResponse Dropoff,
    IReadOnlyList<ParcelEventResponse> Timeline,
    TrackedDriver? Driver);

/// <summary>
/// The public tracking page's data. No account: the secret in the link is the only key, and a wrong
/// code or key answers 404, the same as a parcel that does not exist.
/// </summary>
internal static class TrackingEndpoints
{
    /// <summary>Recipients refresh the page; a few seconds old is fine for them and spares the database.</summary>
    public static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(5);

    /// <summary>The cache key of a parcel's tracking answer. <see cref="ParcelService"/> removes it after every change.</summary>
    public static string CacheKey(string trackingCode) => $"track:{trackingCode}";

    public static IEndpointRouteBuilder MapTrackingEndpoints(this IEndpointRouteBuilder v1)
    {
        v1.MapGet("/track/{code}", TrackAsync).AllowAnonymous().WithTags("Tracking").WithName("TrackParcel")
            .WithSummary("The tracking page's data: status, timeline, and the driver's position while out for delivery");
        return v1;
    }

    private static async Task<Results<Ok<TrackingResponse>, NotFound>> TrackAsync(
        string code,
        [AsParameters] TrackQuery query,
        HybridCache cache,
        ParcelStore parcels,
        FleetStore fleet,
        TrackingLinks links,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var normalized = code.ToUpperInvariant();
        if (!TrackingCodes.IsWellFormed(normalized))
        {
            return TypedResults.NotFound();
        }

        // Keyed by the code only; the key is checked on the cached value, so a wrong key never reads
        // the database twice and never gets a right key's answer.
        var tracked = await cache.GetOrCreateAsync(
            CacheKey(normalized),
            async token => await LoadAsync(normalized, parcels, fleet, token),
            new HybridCacheEntryOptions { Expiration = CacheFor, LocalCacheExpiration = CacheFor },
            cancellationToken: cancellationToken);
        if (tracked is null || !links.Matches(tracked.ParcelId, query.Key))
        {
            return TypedResults.NotFound();
        }

        http.Response.Headers.CacheControl = "private, max-age=5";
        return TypedResults.Ok(tracked.Response);
    }

    private static async Task<CachedTracking?> LoadAsync(string code, ParcelStore parcels, FleetStore fleet, CancellationToken cancellationToken)
    {
        if (await parcels.FindByCodeAsync(code, cancellationToken) is not { } parcel)
        {
            return null;
        }

        var shop = await parcels.FindShopAsync(parcel.ShopId, cancellationToken);
        var timeline = await parcels.TimelineAsync(parcel.Id, cancellationToken);
        TrackedDriver? driver = null;
        if (parcel.DriverId is { } driverId && ParcelRules.IsOpen(parcel.Status) && await fleet.FindDriverAsync(driverId, cancellationToken) is { } found)
        {
            var showPosition = ParcelRules.ShowsDriver(parcel.Status) && found.OnShift && found.LastPosition is not null;
            driver = new TrackedDriver(
                found.Name.Split(' ', 2)[0],
                found.Vehicle.ToString(),
                showPosition ? ParcelViews.Point(found.LastPosition!) : null,
                showPosition ? found.LastSeenAt : null);
        }

        return new CachedTracking(parcel.Id, new TrackingResponse(
            parcel.TrackingCode,
            parcel.Status.ToString(),
            shop?.Name ?? "",
            parcel.RecipientName,
            parcel.DropoffAddress,
            ParcelViews.Point(parcel.DropoffLocation),
            [.. timeline.Select(ParcelViews.ToResponse)],
            driver));
    }

    /// <summary>What the cache keeps: the answer and the parcel id the link key is checked against.</summary>
    internal sealed record CachedTracking(Guid ParcelId, TrackingResponse Response);
}
