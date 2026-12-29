using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.FeatureManagement.AspNetCore;

namespace Dispatch.Api.Features.Fleet;

public sealed record NearestDriversQuery
{
    [Range(1, 20)]
    public int? Limit { get; init; }
}

public sealed record TrailQuery
{
    /// <summary>How far back, in minutes. At most two days, which is all that is kept.</summary>
    [Range(1, 2880)]
    public int? Minutes { get; init; }
}

/// <summary>The dispatcher's side: the board, giving parcels to drivers, drivers' trails and manifests, search.</summary>
internal static class DispatchEndpoints
{
    /// <summary>A driver counts as available when their phone reported within this time.</summary>
    public static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(10);

    public static IEndpointRouteBuilder MapDispatchEndpoints(this IEndpointRouteBuilder v1)
    {
        var dispatch = v1.MapGroup("/dispatch").WithTags("Dispatch").RequireAuthorization();
        dispatch.MapGet("/board", BoardAsync).WithName("GetBoard").WithSummary("Unassigned and moving parcels, and every driver with where they are");
        dispatch.MapGet("/parcels", ListAsync).WithName("ListDepotParcels").WithSummary("The depot's parcels, newest first: filter by status, booking day and driver");
        dispatch.MapGet("/parcels/{id:guid}", GetAsync).WithName("GetDepotParcel").WithSummary("A parcel of the depot with its timeline");
        dispatch.MapGet("/parcels/{id:guid}/nearest-drivers", NearestAsync).WithName("NearestDrivers")
            .WithSummary("Drivers on shift nearest to the parcel's pickup, with how many parcels they already have");
        dispatch.MapPost("/parcels/{id:guid}/assign", AssignAsync).WithName("AssignParcel").WithSummary("Give the parcel to a driver, or move it to another before pickup");
        dispatch.MapPost("/parcels/{id:guid}/unassign", UnassignAsync).WithName("UnassignParcel").WithSummary("Put an assigned parcel back on the board");
        dispatch.MapGet("/drivers", DriversAsync).WithName("ListDrivers").WithSummary("The depot's drivers");
        dispatch.MapGet("/drivers/{id:guid}/trail", TrailAsync).WithFeatureGate(FeatureFlags.DriverTrails).WithName("GetDriverTrail").WithSummary("Where a driver has been recently, oldest first");
        dispatch.MapGet("/drivers/{id:guid}/manifest.pdf", ManifestPdfAsync).WithName("DriverManifestPdf").WithSummary("A driver's parcels of a day, as a printable PDF");
        dispatch.MapGet("/drivers/{id:guid}/manifest.csv", ManifestCsvAsync).WithName("DriverManifestCsv").WithSummary("A driver's parcels of a day, as CSV");
        dispatch.MapGet("/shops", ShopsAsync).WithName("ListShops").WithSummary("The shops the depot serves");
        dispatch.MapGet("/search", SearchAsync).WithName("SearchParcels").WithSummary("Find the depot's parcels by code, recipient, street or shop, forgiving typos");
        return v1;
    }

    private static async Task<Results<Ok<BoardResponse>, ProblemHttpResult>> BoardAsync(
        ClaimsPrincipal user, Membership membership, FleetStore fleet, ParcelStore parcels, ParcelViews views, CancellationToken cancellationToken)
    {
        if (await DepotOfAsync(user, membership, fleet, cancellationToken) is not (_, { } depot))
        {
            return DispatchProblems.NotMember("dispatcher");
        }

        var unassigned = await parcels.UnassignedAsync(depot.Id, 200, cancellationToken);
        var moving = await parcels.InProgressAsync(depot.Id, cancellationToken);
        var drivers = await fleet.DriversOfAsync(depot.Id, cancellationToken);
        return TypedResults.Ok(new BoardResponse(
            FleetViews.ToResponse(depot),
            await views.ToResponsesAsync(unassigned, cancellationToken),
            await views.ToResponsesAsync(moving, cancellationToken),
            [.. drivers.Select(row => FleetViews.ToResponse(row.Driver, row.OpenStops))]));
    }

    private static async Task<Results<Ok<PagedResult<ParcelResponse>>, ProblemHttpResult>> ListAsync(
        [AsParameters] ParcelListQuery query, ClaimsPrincipal user, Membership membership, FleetStore fleet, ParcelStore parcels, ParcelViews views, CancellationToken cancellationToken)
    {
        if (await DepotOfAsync(user, membership, fleet, cancellationToken) is not (_, { } depot))
        {
            return DispatchProblems.NotMember("dispatcher");
        }

        var page = await ParcelStore.ListAsync(parcels.OfDepot(depot.Id), ParcelQueries.Filter(query, depot), query.Page ?? 1, query.PageSize ?? Paging.DefaultPageSize, cancellationToken);
        return TypedResults.Ok(new PagedResult<ParcelResponse>(await views.ToResponsesAsync(page.Items, cancellationToken), page.Page, page.PageSize, page.TotalCount));
    }

    private static async Task<Results<Ok<ParcelDetailResponse>, NotFound, ProblemHttpResult>> GetAsync(
        Guid id, ClaimsPrincipal user, Membership membership, ParcelStore parcels, ParcelViews views, CancellationToken cancellationToken)
    {
        if (await membership.DispatcherAsync(user, cancellationToken) is not { } dispatcher)
        {
            return DispatchProblems.NotMember("dispatcher");
        }

        if (await parcels.FindAsync(id, cancellationToken) is not { } parcel || parcel.DepotId != dispatcher.DepotId)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(await ParcelQueries.DetailAsync(parcel, parcels, views, cancellationToken));
    }

    private static async Task<Results<Ok<List<NearbyDriverResponse>>, NotFound, ProblemHttpResult>> NearestAsync(
        Guid id,
        [AsParameters] NearestDriversQuery query,
        ClaimsPrincipal user,
        Membership membership,
        FleetStore fleet,
        ParcelStore parcels,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (await membership.DispatcherAsync(user, cancellationToken) is not { } dispatcher)
        {
            return DispatchProblems.NotMember("dispatcher");
        }

        if (await parcels.FindAsync(id, cancellationToken) is not { } parcel || parcel.DepotId != dispatcher.DepotId)
        {
            return TypedResults.NotFound();
        }

        // Until pickup the driver must go to the shop; after it, to the recipient.
        var shop = await parcels.FindShopAsync(parcel.ShopId, cancellationToken);
        var target = parcel.Status == ParcelStatus.PickedUp || shop is null ? parcel.DropoffLocation : shop.Location;
        var nearby = await fleet.NearestAsync(dispatcher.DepotId, target, time.GetUtcNow(), FreshFor, query.Limit ?? 5, cancellationToken);
        return TypedResults.Ok(nearby.Select(row => new NearbyDriverResponse(FleetViews.ToResponse(row.Driver, row.OpenStops), Math.Round(row.DistanceMetres))).ToList());
    }

    private static async Task<Results<Ok<ParcelResponse>, NotFound, ProblemHttpResult>> AssignAsync(
        Guid id, AssignParcelRequest request, ClaimsPrincipal user, Membership membership, ParcelService service, ParcelViews views, CancellationToken cancellationToken)
    {
        if (await membership.DispatcherAsync(user, cancellationToken) is not { } dispatcher)
        {
            return DispatchProblems.NotMember("dispatcher");
        }

        return await ParcelQueries.AnswerAsync(await service.AssignAsync(dispatcher, id, request.DriverId!.Value, request.Version, cancellationToken), views, cancellationToken);
    }

    private static async Task<Results<Ok<ParcelResponse>, NotFound, ProblemHttpResult>> UnassignAsync(
        Guid id, ClaimsPrincipal user, Membership membership, ParcelService service, ParcelViews views, CancellationToken cancellationToken)
    {
        if (await membership.DispatcherAsync(user, cancellationToken) is not { } dispatcher)
        {
            return DispatchProblems.NotMember("dispatcher");
        }

        return await ParcelQueries.AnswerAsync(await service.UnassignAsync(dispatcher, id, cancellationToken), views, cancellationToken);
    }

    private static async Task<Results<Ok<List<DriverResponse>>, ProblemHttpResult>> DriversAsync(
        ClaimsPrincipal user, Membership membership, FleetStore fleet, CancellationToken cancellationToken)
    {
        if (await membership.DispatcherAsync(user, cancellationToken) is not { } dispatcher)
        {
            return DispatchProblems.NotMember("dispatcher");
        }

        var drivers = await fleet.DriversOfAsync(dispatcher.DepotId, cancellationToken);
        return TypedResults.Ok(drivers.Select(row => FleetViews.ToResponse(row.Driver, row.OpenStops)).ToList());
    }

    private static async Task<Results<Ok<List<TrailPoint>>, NotFound, ProblemHttpResult>> TrailAsync(
        Guid id, [AsParameters] TrailQuery query, ClaimsPrincipal user, Membership membership, FleetStore fleet, TimeProvider time, CancellationToken cancellationToken)
    {
        if (await membership.DispatcherAsync(user, cancellationToken) is not { } dispatcher)
        {
            return DispatchProblems.NotMember("dispatcher");
        }

        if (await fleet.FindDriverAsync(id, cancellationToken) is not { } driver || driver.DepotId != dispatcher.DepotId)
        {
            return TypedResults.NotFound();
        }

        var since = time.GetUtcNow().AddMinutes(-(query.Minutes ?? 60));
        var trail = await fleet.TrailAsync(driver.Id, since, 2_000, cancellationToken);
        return TypedResults.Ok(trail.Select(point => new TrailPoint(point.Location.Y, point.Location.X, point.At)).ToList());
    }

    private static async Task<IResult> ManifestPdfAsync(
        Guid id, DateOnly? date, ClaimsPrincipal user, Membership membership, FleetStore fleet, ParcelStore parcels, ParcelViews views, TimeProvider time, CancellationToken cancellationToken) =>
        await ManifestAsync(id, date, user, membership, fleet, time, async (driver, depot, day) =>
            await Manifests.PdfAsync(driver, depot, day, parcels, views, time, cancellationToken), cancellationToken);

    private static async Task<IResult> ManifestCsvAsync(
        Guid id, DateOnly? date, ClaimsPrincipal user, Membership membership, FleetStore fleet, ParcelStore parcels, ParcelViews views, HttpContext http, TimeProvider time, CancellationToken cancellationToken) =>
        await ManifestAsync(id, date, user, membership, fleet, time, async (driver, depot, day) =>
        {
            await Manifests.CsvAsync(http, driver, depot, day, parcels, views, cancellationToken);
            return Results.Empty;
        }, cancellationToken);

    private static async Task<IResult> ManifestAsync(
        Guid id, DateOnly? date, ClaimsPrincipal user, Membership membership, FleetStore fleet, TimeProvider time, Func<Driver, Depot, DateOnly, Task<IResult>> write, CancellationToken cancellationToken)
    {
        if (await DepotOfAsync(user, membership, fleet, cancellationToken) is not (_, { } depot))
        {
            return DispatchProblems.NotMember("dispatcher");
        }

        if (await fleet.FindDriverAsync(id, cancellationToken) is not { } driver || driver.DepotId != depot.Id)
        {
            return TypedResults.NotFound();
        }

        return await write(driver, depot, date ?? DepotClock.Today(depot, time));
    }

    private static async Task<Results<Ok<List<ShopResponse>>, ProblemHttpResult>> ShopsAsync(
        ClaimsPrincipal user, Membership membership, ParcelStore parcels, CancellationToken cancellationToken)
    {
        if (await membership.DispatcherAsync(user, cancellationToken) is not { } dispatcher)
        {
            return DispatchProblems.NotMember("dispatcher");
        }

        var shops = await parcels.ShopsOfAsync(dispatcher.DepotId, cancellationToken);
        return TypedResults.Ok(shops.Select(shop => new ShopResponse(shop.Id, shop.Name, shop.Address, ParcelViews.Point(shop.Location), shop.DepotId)).ToList());
    }

    private static async Task<Results<Ok<PageSlice<ParcelSearchHit>>, ProblemHttpResult>> SearchAsync(
        [AsParameters] ParcelSearchQuery query, ClaimsPrincipal user, Membership membership, IParcelSearch search, CancellationToken cancellationToken)
    {
        if (await membership.DispatcherAsync(user, cancellationToken) is not { } dispatcher)
        {
            return DispatchProblems.NotMember("dispatcher");
        }

        // A dispatcher searches the whole depot; search always filters by it on the server.
        return TypedResults.Ok(await search.SearchAsync(query.Q!, dispatcher.DepotId, shopId: null, query.PageNumber, query.PageLength, cancellationToken));
    }

    /// <summary>The caller's dispatcher row and its depot, or null when the caller is not a dispatcher.</summary>
    private static async Task<(Dispatcher Dispatcher, Depot Depot)?> DepotOfAsync(ClaimsPrincipal user, Membership membership, FleetStore fleet, CancellationToken cancellationToken) =>
        await membership.DispatcherAsync(user, cancellationToken) is { } dispatcher && await fleet.FindDepotAsync(dispatcher.DepotId, cancellationToken) is { } depot
            ? (dispatcher, depot)
            : null;
}
